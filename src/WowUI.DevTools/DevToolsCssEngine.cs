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
        "display", "box-sizing", "aspect-ratio", "position", "top", "right", "bottom", "left", "inset", "z-index",
        "width", "height", "min-width", "max-width", "min-height", "max-height",
        "margin", "margin-top", "margin-right", "margin-bottom", "margin-left",
        "padding", "padding-top", "padding-right", "padding-bottom", "padding-left",
        "flex", "flex-flow", "flex-direction", "flex-wrap", "justify-content", "align-items", "align-self", "align-content",
        "flex-grow", "flex-shrink", "flex-basis", "order", "gap", "row-gap", "column-gap",
        "grid-template-columns", "grid-template-rows", "grid-column", "grid-row",
        "overflow", "overflow-x", "overflow-y",
        "background", "background-color", "background-image", "color",
        "border", "border-top", "border-right", "border-bottom", "border-left",
        "border-width", "border-style", "border-color", "border-radius",
        "border-top-width", "border-right-width", "border-bottom-width", "border-left-width",
        "border-top-style", "border-right-style", "border-bottom-style", "border-left-style",
        "border-top-color", "border-right-color", "border-bottom-color", "border-left-color",
        "box-shadow", "opacity",
        "font-size", "font-weight", "line-height", "font-family", "text-align", "white-space", "text-overflow", "direction",
        "transform", "transform-origin", "transition", "transition-property", "transition-duration", "transition-timing-function", "transition-delay",
        "animation", "animation-name", "animation-duration", "animation-timing-function", "animation-delay",
        "animation-iteration-count", "animation-direction", "animation-fill-mode", "animation-play-state",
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
            "borderstyle" => "border-style",
            "bordertopstyle" => "border-top-style",
            "borderrightstyle" => "border-right-style",
            "borderbottomstyle" => "border-bottom-style",
            "borderleftstyle" => "border-left-style",
            "bordertopcolor" => "border-top-color",
            "borderrightcolor" => "border-right-color",
            "borderbottomcolor" => "border-bottom-color",
            "borderleftcolor" => "border-left-color",
            "backgroundimage" => "background-image",
            "textalign" => "text-align",
            "whitespace" => "white-space",
            "textoverflow" => "text-overflow",
            "flexflow" => "flex-flow",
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
            "boxsizing" => "box-sizing",
            "aspectratio" => "aspect-ratio",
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
            "transformorigin" => "transform-origin",
            "transitionproperty" => "transition-property",
            "transitionduration" => "transition-duration",
            "transitiontimingfunction" => "transition-timing-function",
            "transitiondelay" => "transition-delay",
            "animationname" => "animation-name",
            "animationduration" => "animation-duration",
            "animationtimingfunction" => "animation-timing-function",
            "animationdelay" => "animation-delay",
            "animationiterationcount" => "animation-iteration-count",
            "animationdirection" => "animation-direction",
            "animationfillmode" => "animation-fill-mode",
            "animationplaystate" => "animation-play-state",
            _ => trimmed.ToLowerInvariant()
        };
    }

    /// <summary>Returns true if <paramref name="canonicalProp"/> is backed by <see cref="LayoutStyleTable"/> rather than <see cref="StyleDeclaration"/>.</summary>
    public static bool IsExtendedLayoutProperty(string canonicalProp) => canonicalProp switch
    {
        "display" or "box-sizing" or "aspect-ratio" or "position" or "top" or "right" or "bottom" or "left" or "inset" or "z-index"
            or "min-width" or "max-width" or "min-height" or "max-height"
            or "flex" or "flex-flow" or "flex-wrap" or "flex-shrink" or "flex-basis" or "align-self" or "align-content" or "order"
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
                if (val.Equals("none", StringComparison.OrdinalIgnoreCase))
                {
                    decl.Background = new ColorRgba(0, 0, 0, 0);
                    decl.BackgroundGradientCss = Optional<string?>.None;
                    decl.BackgroundUsesCurrentColor = false;
                    return true;
                }
                if (val.Equals("currentColor", StringComparison.OrdinalIgnoreCase))
                {
                    decl.Background = Optional<ColorRgba>.None;
                    decl.BackgroundGradientCss = Optional<string?>.None;
                    decl.BackgroundUsesCurrentColor = true;
                    return true;
                }
                if (val.StartsWith("linear-gradient(", StringComparison.OrdinalIgnoreCase) ||
                    val.StartsWith("radial-gradient(", StringComparison.OrdinalIgnoreCase))
                {
                    decl.BackgroundGradientCss = val;
                    return true;
                }
                if (!ColorRgba.TryParse(val, out var bg)) { error = Invalid(canonicalProp, val); return false; }
                decl.Background = bg;
                decl.BackgroundGradientCss = Optional<string?>.None;
                decl.BackgroundUsesCurrentColor = false;
                return true;

            case "background-image":
                if (val.Equals("none", StringComparison.OrdinalIgnoreCase))
                {
                    decl.BackgroundGradientCss = (string?)null;
                    return true;
                }
                if (val.StartsWith("linear-gradient(", StringComparison.OrdinalIgnoreCase) ||
                    val.StartsWith("radial-gradient(", StringComparison.OrdinalIgnoreCase))
                {
                    decl.BackgroundGradientCss = val;
                    return true;
                }
                error = Invalid(canonicalProp, val);
                return false;

            case "color":
                if (!ColorRgba.TryParse(val, out var fg)) { error = Invalid(canonicalProp, val); return false; }
                decl.Color = fg;
                return true;

            case "border-color":
                if (val.Equals("currentColor", StringComparison.OrdinalIgnoreCase)) { decl.BorderColor = Optional<ColorRgba>.None; decl.BorderColorUsesCurrentColor = true; return true; }
                if (!ColorRgba.TryParse(val, out var bc)) { error = Invalid(canonicalProp, val); return false; }
                decl.BorderColor = bc;
                decl.BorderColorUsesCurrentColor = false;
                return true;

            case "border-top-color":
                if (val.Equals("currentColor", StringComparison.OrdinalIgnoreCase)) { decl.BorderTopColor = Optional<ColorRgba>.None; decl.BorderTopColorUsesCurrentColor = true; return true; }
                if (!ColorRgba.TryParse(val, out var btc)) { error = Invalid(canonicalProp, val); return false; }
                decl.BorderTopColor = btc; decl.BorderTopColorUsesCurrentColor = false; return true;

            case "border-right-color":
                if (val.Equals("currentColor", StringComparison.OrdinalIgnoreCase)) { decl.BorderRightColor = Optional<ColorRgba>.None; decl.BorderRightColorUsesCurrentColor = true; return true; }
                if (!ColorRgba.TryParse(val, out var brc)) { error = Invalid(canonicalProp, val); return false; }
                decl.BorderRightColor = brc; decl.BorderRightColorUsesCurrentColor = false; return true;

            case "border-bottom-color":
                if (val.Equals("currentColor", StringComparison.OrdinalIgnoreCase)) { decl.BorderBottomColor = Optional<ColorRgba>.None; decl.BorderBottomColorUsesCurrentColor = true; return true; }
                if (!ColorRgba.TryParse(val, out var bbc)) { error = Invalid(canonicalProp, val); return false; }
                decl.BorderBottomColor = bbc; decl.BorderBottomColorUsesCurrentColor = false; return true;

            case "border-left-color":
                if (val.Equals("currentColor", StringComparison.OrdinalIgnoreCase)) { decl.BorderLeftColor = Optional<ColorRgba>.None; decl.BorderLeftColorUsesCurrentColor = true; return true; }
                if (!ColorRgba.TryParse(val, out var blc)) { error = Invalid(canonicalProp, val); return false; }
                decl.BorderLeftColor = blc; decl.BorderLeftColorUsesCurrentColor = false; return true;

            case "border-style":
                if (!TryParseBorderStyleKeyword(val, out var bStyle)) { error = Invalid(canonicalProp, val); return false; }
                decl.BorderStyle = bStyle;
                decl.BorderTopStyle = Optional<CssBorderStyle>.None;
                decl.BorderRightStyle = Optional<CssBorderStyle>.None;
                decl.BorderBottomStyle = Optional<CssBorderStyle>.None;
                decl.BorderLeftStyle = Optional<CssBorderStyle>.None;
                return true;

            case "border-top-style":
                if (!TryParseBorderStyleKeyword(val, out var bts)) { error = Invalid(canonicalProp, val); return false; }
                decl.BorderTopStyle = bts; return true;
            case "border-right-style":
                if (!TryParseBorderStyleKeyword(val, out var brs)) { error = Invalid(canonicalProp, val); return false; }
                decl.BorderRightStyle = brs; return true;
            case "border-bottom-style":
                if (!TryParseBorderStyleKeyword(val, out var bbs)) { error = Invalid(canonicalProp, val); return false; }
                decl.BorderBottomStyle = bbs; return true;
            case "border-left-style":
                if (!TryParseBorderStyleKeyword(val, out var bls)) { error = Invalid(canonicalProp, val); return false; }
                decl.BorderLeftStyle = bls; return true;

            case "border":
                if (val.Equals("none", StringComparison.OrdinalIgnoreCase) || val == "0")
                {
                    decl.Border = EdgeInsets.All(0f);
                    decl.BorderLength = Optional<CssEdgeInsets>.None;
                    decl.BorderStyle = CssBorderStyle.None;
                    return true;
                }
                if (TryParseBorderShorthandWithStyle(val, out var bwPx, out var bColor, out var bParsedStyle))
                {
                    decl.Border = EdgeInsets.All(bwPx);
                    decl.BorderLength = Optional<CssEdgeInsets>.None;
                    if (bColor.HasValue) { decl.BorderColor = bColor.Value; decl.BorderColorUsesCurrentColor = false; }
                    if (bParsedStyle.HasValue) decl.BorderStyle = bParsedStyle.Value;
                    return true;
                }
                error = Invalid(canonicalProp, val);
                return false;

            case "border-top":
            case "border-right":
            case "border-bottom":
            case "border-left":
                if (val.Equals("none", StringComparison.OrdinalIgnoreCase) || val == "0")
                {
                    if (canonicalProp == "border-top") { decl.BorderTop = 0f; decl.BorderTopLength = Optional<CssLength>.None; decl.BorderTopStyle = CssBorderStyle.None; }
                    else if (canonicalProp == "border-right") { decl.BorderRight = 0f; decl.BorderRightLength = Optional<CssLength>.None; decl.BorderRightStyle = CssBorderStyle.None; }
                    else if (canonicalProp == "border-bottom") { decl.BorderBottom = 0f; decl.BorderBottomLength = Optional<CssLength>.None; decl.BorderBottomStyle = CssBorderStyle.None; }
                    else { decl.BorderLeft = 0f; decl.BorderLeftLength = Optional<CssLength>.None; decl.BorderLeftStyle = CssBorderStyle.None; }
                    return true;
                }
                if (TryParseBorderShorthandWithStyle(val, out var sbwPx, out var sbColor, out var sbStyle))
                {
                    if (canonicalProp == "border-top") { decl.BorderTop = sbwPx; decl.BorderTopLength = Optional<CssLength>.None; if (sbColor.HasValue) decl.BorderTopColor = sbColor.Value; if (sbStyle.HasValue) decl.BorderTopStyle = sbStyle.Value; }
                    else if (canonicalProp == "border-right") { decl.BorderRight = sbwPx; decl.BorderRightLength = Optional<CssLength>.None; if (sbColor.HasValue) decl.BorderRightColor = sbColor.Value; if (sbStyle.HasValue) decl.BorderRightStyle = sbStyle.Value; }
                    else if (canonicalProp == "border-bottom") { decl.BorderBottom = sbwPx; decl.BorderBottomLength = Optional<CssLength>.None; if (sbColor.HasValue) decl.BorderBottomColor = sbColor.Value; if (sbStyle.HasValue) decl.BorderBottomStyle = sbStyle.Value; }
                    else { decl.BorderLeft = sbwPx; decl.BorderLeftLength = Optional<CssLength>.None; if (sbColor.HasValue) decl.BorderLeftColor = sbColor.Value; if (sbStyle.HasValue) decl.BorderLeftStyle = sbStyle.Value; }
                    return true;
                }
                error = Invalid(canonicalProp, val);
                return false;

            case "text-align":
                switch (val.ToLowerInvariant())
                {
                    case "left": decl.TextAlign = CssTextAlign.Left; return true;
                    case "center": decl.TextAlign = CssTextAlign.Center; return true;
                    case "right": decl.TextAlign = CssTextAlign.Right; return true;
                    case "start": decl.TextAlign = CssTextAlign.Start; return true;
                    case "end": decl.TextAlign = CssTextAlign.End; return true;
                    case "justify": decl.TextAlign = CssTextAlign.Justify; return true;
                    default: error = Invalid(canonicalProp, val); return false;
                }

            case "white-space":
                switch (val.ToLowerInvariant())
                {
                    case "normal": decl.WhiteSpace = CssWhiteSpace.Normal; return true;
                    case "nowrap": decl.WhiteSpace = CssWhiteSpace.NoWrap; return true;
                    case "pre": decl.WhiteSpace = CssWhiteSpace.Pre; return true;
                    case "pre-wrap": decl.WhiteSpace = CssWhiteSpace.PreWrap; return true;
                    case "pre-line": decl.WhiteSpace = CssWhiteSpace.PreLine; return true;
                    default: error = Invalid(canonicalProp, val); return false;
                }

            case "text-overflow":
                switch (val.ToLowerInvariant())
                {
                    case "clip": decl.TextOverflow = CssTextOverflow.Clip; return true;
                    case "ellipsis": decl.TextOverflow = CssTextOverflow.Ellipsis; return true;
                    default: error = Invalid(canonicalProp, val); return false;
                }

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
                if (canonicalProp == "border-top-width") { decl.BorderTop = bEdge; decl.BorderTopLength = Optional<CssLength>.None; }
                else if (canonicalProp == "border-right-width") { decl.BorderRight = bEdge; decl.BorderRightLength = Optional<CssLength>.None; }
                else if (canonicalProp == "border-bottom-width") { decl.BorderBottom = bEdge; decl.BorderBottomLength = Optional<CssLength>.None; }
                else { decl.BorderLeft = bEdge; decl.BorderLeftLength = Optional<CssLength>.None; }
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
                if (TryParseNumber(val, allowPxSuffix: true, out var padEdge) && padEdge >= 0f)
                {
                    if (canonicalProp == "padding-top") { decl.PaddingTop = padEdge; decl.PaddingTopLength = Optional<CssLength>.None; }
                    else if (canonicalProp == "padding-right") { decl.PaddingRight = padEdge; decl.PaddingRightLength = Optional<CssLength>.None; }
                    else if (canonicalProp == "padding-bottom") { decl.PaddingBottom = padEdge; decl.PaddingBottomLength = Optional<CssLength>.None; }
                    else { decl.PaddingLeft = padEdge; decl.PaddingLeftLength = Optional<CssLength>.None; }
                    return true;
                }
                if (CssLength.TryParse(val, out var padEdgeLen) && !padEdgeLen.IsAuto && IsNonNegativeLength(padEdgeLen))
                {
                    if (canonicalProp == "padding-top") { decl.PaddingTopLength = padEdgeLen; decl.PaddingTop = Optional<float>.None; }
                    else if (canonicalProp == "padding-right") { decl.PaddingRightLength = padEdgeLen; decl.PaddingRight = Optional<float>.None; }
                    else if (canonicalProp == "padding-bottom") { decl.PaddingBottomLength = padEdgeLen; decl.PaddingBottom = Optional<float>.None; }
                    else { decl.PaddingLeftLength = padEdgeLen; decl.PaddingLeft = Optional<float>.None; }
                    return true;
                }
                error = Invalid(canonicalProp, val);
                return false;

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
                if (TryParseNumber(val, allowPxSuffix: true, out var marEdge))
                {
                    if (canonicalProp == "margin-top") { decl.MarginTop = marEdge; decl.MarginTopLength = Optional<CssLength>.None; }
                    else if (canonicalProp == "margin-right") { decl.MarginRight = marEdge; decl.MarginRightLength = Optional<CssLength>.None; }
                    else if (canonicalProp == "margin-bottom") { decl.MarginBottom = marEdge; decl.MarginBottomLength = Optional<CssLength>.None; }
                    else { decl.MarginLeft = marEdge; decl.MarginLeftLength = Optional<CssLength>.None; }
                    return true;
                }
                if (CssLength.TryParse(val, out var marEdgeLen) && !marEdgeLen.IsAuto)
                {
                    if (canonicalProp == "margin-top") { decl.MarginTopLength = marEdgeLen; decl.MarginTop = Optional<float>.None; }
                    else if (canonicalProp == "margin-right") { decl.MarginRightLength = marEdgeLen; decl.MarginRight = Optional<float>.None; }
                    else if (canonicalProp == "margin-bottom") { decl.MarginBottomLength = marEdgeLen; decl.MarginBottom = Optional<float>.None; }
                    else { decl.MarginLeftLength = marEdgeLen; decl.MarginLeft = Optional<float>.None; }
                    return true;
                }
                error = Invalid(canonicalProp, val);
                return false;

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

            case "text-shadow":
                if (!TextShadowToken.TryParse(val, out var textShadowVal)) { error = Invalid(canonicalProp, val); return false; }
                decl.TextShadow = textShadowVal;
                return true;

            case "box-shadow":
                if (!TryParseBoxShadow(val, out var shadow)) { error = Invalid(canonicalProp, val); return false; }
                decl.BoxShadow = shadow;
                return true;

            case "transform":
                if (!CssTransformParser.TryParse(val, out var tr)) { error = Invalid(canonicalProp, val); return false; }
                decl.TranslateX = tr.TranslateX;
                decl.TranslateY = tr.TranslateY;
                decl.ScaleX = tr.ScaleX;
                decl.ScaleY = tr.ScaleY;
                decl.RotationDeg = tr.RotationDeg;
                decl.SkewXDeg = tr.SkewXDeg;
                decl.SkewYDeg = tr.SkewYDeg;
                decl.TransformMatrix = tr.HasCustomMatrix
                    ? new System.Numerics.Matrix3x2(tr.M11, tr.M12, tr.M21, tr.M22, 0f, 0f)
                    : Optional<System.Numerics.Matrix3x2>.None;
                return true;

            case "transform-origin":
                if (!CssTransformParser.TryParseOrigin(val, out var ox, out var oy)) { error = Invalid(canonicalProp, val); return false; }
                decl.OriginXRatio = ox;
                decl.OriginYRatio = oy;
                return true;

            case "transition":
                if (!CssTransitionParser.TryParseList(val, out var trSpecs)) { error = Invalid(canonicalProp, val); return false; }
                decl.Transitions = trSpecs;
                return true;

            case "transition-property":
            {
                var parts = SplitTopLevelCommas(val);
                var mask = AnimatableProperty.None;
                for (var i = 0; i < parts.Count; i++)
                {
                    if (!AnimatableProperties.TryParse(parts[i], out var p)) { error = Invalid(canonicalProp, val); return false; }
                    mask |= p;
                }
                decl.TransitionProperty = mask;
                return true;
            }

            case "transition-duration":
                if (!CssTransitionParser.TryParseTimeMs(val, out var tdMs) || tdMs < 0f) { error = Invalid(canonicalProp, val); return false; }
                decl.TransitionDurationMs = tdMs;
                return true;

            case "transition-timing-function":
                if (!CssEasing.TryParse(val, out var te)) { error = Invalid(canonicalProp, val); return false; }
                decl.TransitionTimingFunction = te;
                return true;

            case "transition-delay":
                if (!CssTransitionParser.TryParseTimeMs(val, out var tdelMs)) { error = Invalid(canonicalProp, val); return false; }
                decl.TransitionDelayMs = tdelMs;
                return true;

            case "animation":
                if (!CssAnimationParser.TryParse(val, out var aSpec)) { error = Invalid(canonicalProp, val); return false; }
                decl.Animation = aSpec;
                return true;

            case "animation-name":
                decl.AnimationName = val.Equals("none", StringComparison.OrdinalIgnoreCase) ? null : val;
                return true;

            case "animation-duration":
                if (!CssTransitionParser.TryParseTimeMs(val, out var adMs) || adMs < 0f) { error = Invalid(canonicalProp, val); return false; }
                decl.AnimationDurationMs = adMs;
                return true;

            case "animation-timing-function":
                if (!CssEasing.TryParse(val, out var ae)) { error = Invalid(canonicalProp, val); return false; }
                decl.AnimationTimingFunction = ae;
                return true;

            case "animation-delay":
                if (!CssTransitionParser.TryParseTimeMs(val, out var adelMs)) { error = Invalid(canonicalProp, val); return false; }
                decl.AnimationDelayMs = adelMs;
                return true;

            case "animation-iteration-count":
                if (!CssAnimationParser.TryParseIterationCount(val, out var aic)) { error = Invalid(canonicalProp, val); return false; }
                decl.AnimationIterationCount = aic;
                return true;

            case "animation-direction":
                if (!CssAnimationParser.TryParseDirection(val, out var adir)) { error = Invalid(canonicalProp, val); return false; }
                decl.AnimationDirection = adir;
                return true;

            case "animation-fill-mode":
                if (!CssAnimationParser.TryParseFillMode(val, out var afm)) { error = Invalid(canonicalProp, val); return false; }
                decl.AnimationFillMode = afm;
                return true;

            case "animation-play-state":
                if (!CssAnimationParser.TryParsePlayState(val, out var aps)) { error = Invalid(canonicalProp, val); return false; }
                decl.AnimationPlayState = aps;
                return true;

            case "font-style":
                switch (val.ToLowerInvariant())
                {
                    case "normal": decl.FontStyle = CssFontStyle.Normal; return true;
                    case "italic":
                    case "oblique": decl.FontStyle = CssFontStyle.Italic; return true;
                    default: error = Invalid(canonicalProp, val); return false;
                }

            case "text-decoration":
            case "text-decoration-line":
                {
                    var lineMask = CssTextDecorationLine.None;
                    ColorRgba? tdCol = null;
                    var tdParts = val.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    for (var i = 0; i < tdParts.Length; i++)
                    {
                        var tk = tdParts[i].ToLowerInvariant();
                        if (tk == "none") { lineMask = CssTextDecorationLine.None; }
                        else if (tk == "underline") lineMask |= CssTextDecorationLine.Underline;
                        else if (tk == "overline") lineMask |= CssTextDecorationLine.Overline;
                        else if (tk == "line-through") lineMask |= CssTextDecorationLine.LineThrough;
                        else if (canonicalProp == "text-decoration" && ColorRgba.TryParse(tdParts[i], out var c)) tdCol = c;
                        else { error = Invalid(canonicalProp, val); return false; }
                    }
                    decl.TextDecorationLine = lineMask;
                    if (tdCol.HasValue) decl.TextDecorationColor = tdCol.Value;
                    return true;
                }

            case "text-decoration-color":
                if (!ColorRgba.TryParse(val, out var tdc)) { error = Invalid(canonicalProp, val); return false; }
                decl.TextDecorationColor = tdc;
                return true;

            case "text-transform":
                switch (val.ToLowerInvariant())
                {
                    case "none": decl.TextTransform = CssTextTransform.None; return true;
                    case "uppercase": decl.TextTransform = CssTextTransform.Uppercase; return true;
                    case "lowercase": decl.TextTransform = CssTextTransform.Lowercase; return true;
                    case "capitalize": decl.TextTransform = CssTextTransform.Capitalize; return true;
                    default: error = Invalid(canonicalProp, val); return false;
                }

            case "letter-spacing":
                if (val.Equals("normal", StringComparison.OrdinalIgnoreCase)) { decl.LetterSpacing = 0f; return true; }
                if (!TryParseNumber(val, allowPxSuffix: true, out var lsVal)) { error = Invalid(canonicalProp, val); return false; }
                decl.LetterSpacing = lsVal;
                return true;

            case "word-break":
                switch (val.ToLowerInvariant())
                {
                    case "normal": decl.WordBreak = CssWordBreak.Normal; return true;
                    case "break-all":
                    case "break-word": decl.WordBreak = CssWordBreak.BreakAll; return true;
                    case "keep-all": decl.WordBreak = CssWordBreak.KeepAll; return true;
                    default: error = Invalid(canonicalProp, val); return false;
                }

            case "overflow-wrap":
            case "word-wrap":
                switch (val.ToLowerInvariant())
                {
                    case "normal": decl.OverflowWrap = CssOverflowWrap.Normal; return true;
                    case "break-word": decl.OverflowWrap = CssOverflowWrap.BreakWord; return true;
                    case "anywhere": decl.OverflowWrap = CssOverflowWrap.Anywhere; return true;
                    default: error = Invalid(canonicalProp, val); return false;
                }

            case "visibility":
                switch (val.ToLowerInvariant())
                {
                    case "visible": decl.Visibility = CssVisibility.Visible; return true;
                    case "hidden":
                    case "collapse": decl.Visibility = CssVisibility.Hidden; return true;
                    default: error = Invalid(canonicalProp, val); return false;
                }

            case "pointer-events":
                if (val.Equals("auto", StringComparison.OrdinalIgnoreCase)) { decl.PointerEvents = CssPointerEvents.Auto; return true; }
                if (val.Equals("none", StringComparison.OrdinalIgnoreCase)) { decl.PointerEvents = CssPointerEvents.None; return true; }
                error = Invalid(canonicalProp, val);
                return false;

            case "cursor":
                if (Enum.TryParse<CssCursor>(val.Replace("-", string.Empty, StringComparison.Ordinal), ignoreCase: true, out var curVal))
                {
                    decl.Cursor = curVal;
                    return true;
                }
                error = Invalid(canonicalProp, val);
                return false;

            case "outline":
                if (val.Equals("none", StringComparison.OrdinalIgnoreCase) || val == "0")
                {
                    decl.OutlineWidth = 0f; decl.OutlineStyle = CssBorderStyle.None; return true;
                }
                if (TryParseBorderShorthandWithStyle(val, out var owPx, out var oCol, out var oSty))
                {
                    decl.OutlineWidth = owPx;
                    if (oCol.HasValue) decl.OutlineColor = oCol.Value;
                    if (oSty.HasValue) decl.OutlineStyle = oSty.Value;
                    return true;
                }
                error = Invalid(canonicalProp, val);
                return false;

            case "outline-width":
                if (!TryParseNumber(val, allowPxSuffix: true, out var owVal) || owVal < 0f) { error = Invalid(canonicalProp, val); return false; }
                decl.OutlineWidth = owVal; return true;

            case "outline-style":
                if (!TryParseBorderStyleKeyword(val, out var osVal)) { error = Invalid(canonicalProp, val); return false; }
                decl.OutlineStyle = osVal; return true;

            case "outline-color":
                if (!ColorRgba.TryParse(val, out var ocVal)) { error = Invalid(canonicalProp, val); return false; }
                decl.OutlineColor = ocVal; return true;

            case "outline-offset":
                if (!TryParseNumber(val, allowPxSuffix: true, out var ooVal)) { error = Invalid(canonicalProp, val); return false; }
                decl.OutlineOffset = ooVal; return true;

            case "border-top-left-radius":
            case "border-top-right-radius":
            case "border-bottom-right-radius":
            case "border-bottom-left-radius":
                if (!TryParseNumber(val, allowPxSuffix: true, out var crVal) || crVal < 0f) { error = Invalid(canonicalProp, val); return false; }
                if (canonicalProp == "border-top-left-radius") decl.BorderTopLeftRadius = crVal;
                else if (canonicalProp == "border-top-right-radius") decl.BorderTopRightRadius = crVal;
                else if (canonicalProp == "border-bottom-right-radius") decl.BorderBottomRightRadius = crVal;
                else decl.BorderBottomLeftRadius = crVal;
                return true;

            default:
                if (canonicalProp.StartsWith("--", StringComparison.Ordinal))
                {
                    decl.SetCustomProperty(canonicalProp, val);
                    return true;
                }
                error = $"Unsupported style property '{canonicalProp}'.";
                return false;
        }
    }

    /// <summary>Removes a canonical CSS property from <paramref name="decl"/>. Returns true if recognized.</summary>
    public static bool TryRemoveFromStyleDeclaration(StyleDeclaration decl, string canonicalProp)
    {
        switch (canonicalProp)
        {
            case "background": decl.Background = Optional<ColorRgba>.None; decl.BackgroundGradientCss = Optional<string?>.None; decl.BackgroundUsesCurrentColor = false; return true;
            case "background-image": decl.BackgroundGradientCss = Optional<string?>.None; return true;
            case "color": decl.Color = Optional<ColorRgba>.None; return true;
            case "border-color": decl.BorderColor = Optional<ColorRgba>.None; decl.BorderColorUsesCurrentColor = false; return true;
            case "border-top-color": decl.BorderTopColor = Optional<ColorRgba>.None; decl.BorderTopColorUsesCurrentColor = false; return true;
            case "border-right-color": decl.BorderRightColor = Optional<ColorRgba>.None; decl.BorderRightColorUsesCurrentColor = false; return true;
            case "border-bottom-color": decl.BorderBottomColor = Optional<ColorRgba>.None; decl.BorderBottomColorUsesCurrentColor = false; return true;
            case "border-left-color": decl.BorderLeftColor = Optional<ColorRgba>.None; decl.BorderLeftColorUsesCurrentColor = false; return true;
            case "border-style":
                decl.BorderStyle = Optional<CssBorderStyle>.None;
                decl.BorderTopStyle = Optional<CssBorderStyle>.None;
                decl.BorderRightStyle = Optional<CssBorderStyle>.None;
                decl.BorderBottomStyle = Optional<CssBorderStyle>.None;
                decl.BorderLeftStyle = Optional<CssBorderStyle>.None;
                return true;
            case "border-top-style": decl.BorderTopStyle = Optional<CssBorderStyle>.None; return true;
            case "border-right-style": decl.BorderRightStyle = Optional<CssBorderStyle>.None; return true;
            case "border-bottom-style": decl.BorderBottomStyle = Optional<CssBorderStyle>.None; return true;
            case "border-left-style": decl.BorderLeftStyle = Optional<CssBorderStyle>.None; return true;
            case "border":
                decl.Border = Optional<EdgeInsets>.None;
                decl.BorderLength = Optional<CssEdgeInsets>.None;
                decl.BorderColor = Optional<ColorRgba>.None;
                decl.BorderColorUsesCurrentColor = false;
                decl.BorderStyle = Optional<CssBorderStyle>.None;
                return true;
            case "border-top": decl.BorderTop = Optional<float>.None; decl.BorderTopLength = Optional<CssLength>.None; decl.BorderTopColor = Optional<ColorRgba>.None; decl.BorderTopStyle = Optional<CssBorderStyle>.None; return true;
            case "border-right": decl.BorderRight = Optional<float>.None; decl.BorderRightLength = Optional<CssLength>.None; decl.BorderRightColor = Optional<ColorRgba>.None; decl.BorderRightStyle = Optional<CssBorderStyle>.None; return true;
            case "border-bottom": decl.BorderBottom = Optional<float>.None; decl.BorderBottomLength = Optional<CssLength>.None; decl.BorderBottomColor = Optional<ColorRgba>.None; decl.BorderBottomStyle = Optional<CssBorderStyle>.None; return true;
            case "border-left": decl.BorderLeft = Optional<float>.None; decl.BorderLeftLength = Optional<CssLength>.None; decl.BorderLeftColor = Optional<ColorRgba>.None; decl.BorderLeftStyle = Optional<CssBorderStyle>.None; return true;
            case "border-width":
                decl.Border = Optional<EdgeInsets>.None;
                decl.BorderLength = Optional<CssEdgeInsets>.None;
                return true;
            case "border-top-width": decl.BorderTop = Optional<float>.None; decl.BorderTopLength = Optional<CssLength>.None; return true;
            case "border-right-width": decl.BorderRight = Optional<float>.None; decl.BorderRightLength = Optional<CssLength>.None; return true;
            case "border-bottom-width": decl.BorderBottom = Optional<float>.None; decl.BorderBottomLength = Optional<CssLength>.None; return true;
            case "border-left-width": decl.BorderLeft = Optional<float>.None; decl.BorderLeftLength = Optional<CssLength>.None; return true;
            case "text-align": decl.TextAlign = Optional<CssTextAlign>.None; return true;
            case "white-space": decl.WhiteSpace = Optional<CssWhiteSpace>.None; return true;
            case "text-overflow": decl.TextOverflow = Optional<CssTextOverflow>.None; return true;
            case "border-radius":
                decl.BorderRadius = Optional<float>.None;
                decl.BorderRadiusLength = Optional<CssLength>.None;
                decl.BorderTopLeftRadius = Optional<float>.None;
                decl.BorderTopRightRadius = Optional<float>.None;
                decl.BorderBottomRightRadius = Optional<float>.None;
                decl.BorderBottomLeftRadius = Optional<float>.None;
                return true;
            case "border-top-left-radius": decl.BorderTopLeftRadius = Optional<float>.None; return true;
            case "border-top-right-radius": decl.BorderTopRightRadius = Optional<float>.None; return true;
            case "border-bottom-right-radius": decl.BorderBottomRightRadius = Optional<float>.None; return true;
            case "border-bottom-left-radius": decl.BorderBottomLeftRadius = Optional<float>.None; return true;
            case "font-style": decl.FontStyle = Optional<CssFontStyle>.None; return true;
            case "text-decoration": decl.TextDecorationLine = Optional<CssTextDecorationLine>.None; decl.TextDecorationColor = Optional<ColorRgba>.None; return true;
            case "text-decoration-line": decl.TextDecorationLine = Optional<CssTextDecorationLine>.None; return true;
            case "text-decoration-color": decl.TextDecorationColor = Optional<ColorRgba>.None; return true;
            case "text-transform": decl.TextTransform = Optional<CssTextTransform>.None; return true;
            case "letter-spacing": decl.LetterSpacing = Optional<float>.None; return true;
            case "word-break": decl.WordBreak = Optional<CssWordBreak>.None; return true;
            case "overflow-wrap":
            case "word-wrap": decl.OverflowWrap = Optional<CssOverflowWrap>.None; return true;
            case "text-shadow": decl.TextShadow = Optional<TextShadowToken>.None; return true;
            case "visibility": decl.Visibility = Optional<CssVisibility>.None; return true;
            case "pointer-events": decl.PointerEvents = Optional<CssPointerEvents>.None; return true;
            case "cursor": decl.Cursor = Optional<CssCursor>.None; return true;
            case "outline": decl.OutlineWidth = Optional<float>.None; decl.OutlineStyle = Optional<CssBorderStyle>.None; decl.OutlineColor = Optional<ColorRgba>.None; return true;
            case "outline-width": decl.OutlineWidth = Optional<float>.None; return true;
            case "outline-style": decl.OutlineStyle = Optional<CssBorderStyle>.None; return true;
            case "outline-color": decl.OutlineColor = Optional<ColorRgba>.None; return true;
            case "outline-offset": decl.OutlineOffset = Optional<float>.None; return true;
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
                decl.Padding = Optional<EdgeInsets>.None;
                decl.PaddingLength = Optional<CssEdgeInsets>.None;
                decl.PaddingTop = Optional<float>.None; decl.PaddingRight = Optional<float>.None;
                decl.PaddingBottom = Optional<float>.None; decl.PaddingLeft = Optional<float>.None;
                decl.PaddingTopLength = Optional<CssLength>.None; decl.PaddingRightLength = Optional<CssLength>.None;
                decl.PaddingBottomLength = Optional<CssLength>.None; decl.PaddingLeftLength = Optional<CssLength>.None;
                return true;
            case "padding-top": decl.PaddingTop = Optional<float>.None; decl.PaddingTopLength = Optional<CssLength>.None; return true;
            case "padding-right": decl.PaddingRight = Optional<float>.None; decl.PaddingRightLength = Optional<CssLength>.None; return true;
            case "padding-bottom": decl.PaddingBottom = Optional<float>.None; decl.PaddingBottomLength = Optional<CssLength>.None; return true;
            case "padding-left": decl.PaddingLeft = Optional<float>.None; decl.PaddingLeftLength = Optional<CssLength>.None; return true;
            case "margin":
                decl.Margin = Optional<EdgeInsets>.None;
                decl.MarginLength = Optional<CssEdgeInsets>.None;
                decl.MarginTop = Optional<float>.None; decl.MarginRight = Optional<float>.None;
                decl.MarginBottom = Optional<float>.None; decl.MarginLeft = Optional<float>.None;
                decl.MarginTopLength = Optional<CssLength>.None; decl.MarginRightLength = Optional<CssLength>.None;
                decl.MarginBottomLength = Optional<CssLength>.None; decl.MarginLeftLength = Optional<CssLength>.None;
                return true;
            case "margin-top": decl.MarginTop = Optional<float>.None; decl.MarginTopLength = Optional<CssLength>.None; return true;
            case "margin-right": decl.MarginRight = Optional<float>.None; decl.MarginRightLength = Optional<CssLength>.None; return true;
            case "margin-bottom": decl.MarginBottom = Optional<float>.None; decl.MarginBottomLength = Optional<CssLength>.None; return true;
            case "margin-left": decl.MarginLeft = Optional<float>.None; decl.MarginLeftLength = Optional<CssLength>.None; return true;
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
            case "transform":
                decl.TranslateX = Optional<float>.None; decl.TranslateY = Optional<float>.None;
                decl.ScaleX = Optional<float>.None; decl.ScaleY = Optional<float>.None;
                decl.RotationDeg = Optional<float>.None; decl.SkewXDeg = Optional<float>.None; decl.SkewYDeg = Optional<float>.None;
                decl.TransformMatrix = Optional<System.Numerics.Matrix3x2>.None;
                return true;
            case "transform-origin": decl.OriginXRatio = Optional<float>.None; decl.OriginYRatio = Optional<float>.None; return true;
            case "transition": decl.Transitions = null; return true;
            case "transition-property": decl.TransitionProperty = Optional<AnimatableProperty>.None; return true;
            case "transition-duration": decl.TransitionDurationMs = Optional<float>.None; return true;
            case "transition-timing-function": decl.TransitionTimingFunction = Optional<CssEasing>.None; return true;
            case "transition-delay": decl.TransitionDelayMs = Optional<float>.None; return true;
            case "animation": decl.Animation = Optional<AnimationSpec>.None; return true;
            case "animation-name": decl.AnimationName = Optional<string?>.None; return true;
            case "animation-duration": decl.AnimationDurationMs = Optional<float>.None; return true;
            case "animation-timing-function": decl.AnimationTimingFunction = Optional<CssEasing>.None; return true;
            case "animation-delay": decl.AnimationDelayMs = Optional<float>.None; return true;
            case "animation-iteration-count": decl.AnimationIterationCount = Optional<float>.None; return true;
            case "animation-direction": decl.AnimationDirection = Optional<AnimationDirection>.None; return true;
            case "animation-fill-mode": decl.AnimationFillMode = Optional<AnimationFillMode>.None; return true;
            case "animation-play-state": decl.AnimationPlayState = Optional<AnimationPlayState>.None; return true;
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

            case "box-sizing":
                if (lower == "border-box") { ext.BoxSizing = LayoutBoxSizing.BorderBox; return true; }
                if (lower == "content-box") { ext.BoxSizing = LayoutBoxSizing.ContentBox; return true; }
                error = Invalid(canonicalProp, val);
                return false;

            case "aspect-ratio":
                if (lower == "auto") { ext.AspectRatio = 0f; return true; }
                var slashIdx = val.IndexOf('/');
                if (slashIdx > 0)
                {
                    if (TryParseNumber(val[..slashIdx], allowPxSuffix: false, out var arW) &&
                        TryParseNumber(val[(slashIdx + 1)..], allowPxSuffix: false, out var arH) &&
                        arW > 0f && arH > 0f)
                    {
                        ext.AspectRatio = arW / arH;
                        return true;
                    }
                }
                else if (TryParseNumber(val, allowPxSuffix: false, out var arSingle) && arSingle > 0f)
                {
                    ext.AspectRatio = arSingle;
                    return true;
                }
                error = Invalid(canonicalProp, val);
                return false;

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

            case "inset":
            {
                var parts = val.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 1 || parts.Length > 4) { error = Invalid(canonicalProp, val); return false; }
                Span<LayoutLength> lens = stackalloc LayoutLength[4];
                for (var i = 0; i < parts.Length; i++)
                {
                    if (!TryParseLayoutLength(parts[i], allowNegative: true, out lens[i])) { error = Invalid(canonicalProp, val); return false; }
                }
                if (parts.Length == 1) ext.SetInset(lens[0]);
                else if (parts.Length == 2) ext.SetInset(lens[0], lens[1]);
                else if (parts.Length == 3) ext.SetInset(lens[0], lens[1], lens[2], lens[1]);
                else ext.SetInset(lens[0], lens[1], lens[2], lens[3]);
                return true;
            }

            case "flex":
            {
                if (lower == "none") { ext.HasFlexShrink = true; ext.FlexShrink = 0f; ext.FlexBasis = LayoutLength.Auto; return true; }
                if (lower == "auto" || lower == "initial") { ext.HasFlexShrink = true; ext.FlexShrink = 1f; ext.FlexBasis = LayoutLength.Auto; return true; }
                var parts = val.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 1)
                {
                    if (TryParseNumber(parts[0], allowPxSuffix: false, out var g1) && g1 >= 0f) { ext.HasFlexShrink = true; ext.FlexShrink = 1f; ext.FlexBasis = LayoutLength.Px(0f); return true; }
                    if (TryParseLayoutLength(parts[0], allowNegative: false, out var b1)) { ext.HasFlexShrink = true; ext.FlexShrink = 1f; ext.FlexBasis = b1; return true; }
                }
                else if (parts.Length == 2 && TryParseNumber(parts[0], allowPxSuffix: false, out var g2) && g2 >= 0f)
                {
                    if (TryParseNumber(parts[1], allowPxSuffix: false, out var s2) && s2 >= 0f) { ext.HasFlexShrink = true; ext.FlexShrink = s2; ext.FlexBasis = LayoutLength.Px(0f); return true; }
                    if (TryParseLayoutLength(parts[1], allowNegative: false, out var b2)) { ext.HasFlexShrink = true; ext.FlexShrink = 1f; ext.FlexBasis = b2; return true; }
                }
                else if (parts.Length == 3 && TryParseNumber(parts[0], allowPxSuffix: false, out var g3) && g3 >= 0f && TryParseNumber(parts[1], allowPxSuffix: false, out var s3) && s3 >= 0f && TryParseLayoutLength(parts[2], allowNegative: false, out var b3))
                {
                    ext.HasFlexShrink = true; ext.FlexShrink = s3; ext.FlexBasis = b3; return true;
                }
                error = Invalid(canonicalProp, val);
                return false;
            }

            case "flex-flow":
            {
                var parts = val.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 1 || parts.Length > 2) { error = Invalid(canonicalProp, val); return false; }
                for (var i = 0; i < parts.Length; i++)
                {
                    var tok = parts[i].ToLowerInvariant();
                    if (tok == "row") { ext.HasFlexDirection = true; ext.FlexDirection = FlexDirection.Row; }
                    else if (tok == "column") { ext.HasFlexDirection = true; ext.FlexDirection = FlexDirection.Column; }
                    else if (tok == "row-reverse") { ext.HasFlexDirection = true; ext.FlexDirection = FlexDirection.RowReverse; }
                    else if (tok == "column-reverse") { ext.HasFlexDirection = true; ext.FlexDirection = FlexDirection.ColumnReverse; }
                    else if (tok == "nowrap") ext.FlexWrap = FlexWrap.NoWrap;
                    else if (tok == "wrap") ext.FlexWrap = FlexWrap.Wrap;
                    else if (tok == "wrap-reverse") ext.FlexWrap = FlexWrap.WrapReverse;
                    else { error = Invalid(canonicalProp, val); return false; }
                }
                return true;
            }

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

    private static bool TryParseBorderStyleKeyword(string raw, out CssBorderStyle style)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "solid" or "groove" or "ridge" or "inset" or "outset": style = CssBorderStyle.Solid; return true;
            case "dashed": style = CssBorderStyle.Dashed; return true;
            case "dotted": style = CssBorderStyle.Dotted; return true;
            case "double": style = CssBorderStyle.Double; return true;
            case "none" or "hidden": style = CssBorderStyle.None; return true;
            default: style = CssBorderStyle.Solid; return false;
        }
    }

    private static bool TryParseBorderShorthandWithStyle(string raw, out float widthPx, out ColorRgba? color, out CssBorderStyle? style)
    {
        widthPx = 0f;
        color = null;
        style = null;
        var tokens = SplitWhitespaceRespectingParens(raw);
        if (tokens.Count == 0 || tokens.Count > 3) return false;
        var foundAny = false;
        for (var i = 0; i < tokens.Count; i++)
        {
            var tok = tokens[i];
            if (TryParseBorderStyleKeyword(tok, out var parsedStyle))
            {
                style = parsedStyle;
                foundAny = true;
            }
            else if (tok.Equals("thin", StringComparison.OrdinalIgnoreCase)) { widthPx = 1f; foundAny = true; }
            else if (tok.Equals("medium", StringComparison.OrdinalIgnoreCase)) { widthPx = 2f; foundAny = true; }
            else if (tok.Equals("thick", StringComparison.OrdinalIgnoreCase)) { widthPx = 4f; foundAny = true; }
            else if (TryParseNumber(tok, allowPxSuffix: true, out var w) && w >= 0f)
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
