using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace WowUI.Compiler.Core;

/// <summary>
/// Canonical CSS property catalog, compile-time value/shorthand parsers, and <c>WOW011</c> diagnostic validator
/// shared by <see cref="WowUiParser"/>, <see cref="WowUiCodeEmitter"/>, and <c>WowUI.LanguageServer</c>.
/// Compatible with <c>netstandard2.0</c> and <c>net11.0</c> with zero reflection.
/// </summary>
public static class CssPropertyCatalog
{
    private const int MaxGridRepeatExpansion = 4096;

    private static readonly HashSet<string> SupportedProperties = new HashSet<string>(StringComparer.Ordinal)
    {
        // Core Visual & Box properties (WowUI.Style StyleDeclaration / RuleBuilder)
        "width",
        "height",
        "gap",
        "flex-grow",
        "padding",
        "padding-top",
        "padding-right",
        "padding-bottom",
        "padding-left",
        "margin",
        "margin-top",
        "margin-right",
        "margin-bottom",
        "margin-left",
        "border",
        "border-top",
        "border-right",
        "border-bottom",
        "border-left",
        "border-width",
        "border-top-width",
        "border-right-width",
        "border-bottom-width",
        "border-left-width",
        "border-style",
        "border-top-style",
        "border-right-style",
        "border-bottom-style",
        "border-left-style",
        "border-color",
        "border-top-color",
        "border-right-color",
        "border-bottom-color",
        "border-left-color",
        "border-radius",
        "border-top-left-radius",
        "border-top-right-radius",
        "border-bottom-right-radius",
        "border-bottom-left-radius",
        "background",
        "background-color",
        "background-image",
        "color",
        "font-family",
        "font-size",
        "font-weight",
        "font-style",
        "line-height",
        "text-align",
        "white-space",
        "text-overflow",
        "text-decoration",
        "text-decoration-line",
        "text-decoration-color",
        "text-transform",
        "letter-spacing",
        "word-break",
        "overflow-wrap",
        "word-wrap",
        "text-shadow",
        "direction",
        "visibility",
        "pointer-events",
        "cursor",
        "outline",
        "outline-width",
        "outline-style",
        "outline-color",
        "outline-offset",
        "opacity",
        "box-shadow",
        "transform",
        "transform-origin",
        "transition",
        "transition-property",
        "transition-duration",
        "transition-timing-function",
        "transition-delay",
        "animation",
        "animation-name",
        "animation-duration",
        "animation-timing-function",
        "animation-delay",
        "animation-iteration-count",
        "animation-direction",
        "animation-fill-mode",
        "animation-play-state",

        // Shared Flexbox properties (WowUI.Style + WowUI.Layout ExtendedLayoutStyle)
        "flex",
        "flex-flow",
        "flex-direction",
        "justify-content",
        "align-items",

        // Extended Flexbox, Positioning, Overflow & Grid properties (WowUI.Layout LayoutStyleTable)
        "display",
        "flex-wrap",
        "flex-shrink",
        "flex-basis",
        "align-self",
        "align-content",
        "order",
        "row-gap",
        "column-gap",
        "min-width",
        "max-width",
        "min-height",
        "max-height",
        "overflow",
        "overflow-x",
        "overflow-y",
        "position",
        "top",
        "right",
        "bottom",
        "left",
        "inset",
        "z-index",
        "grid-template-columns",
        "grid-template-rows",
        "grid-template-areas",
        "grid-auto-rows",
        "grid-auto-columns",
        "grid-auto-flow",
        "grid-area",
        "grid-column",
        "grid-row",
        "grid-column-start",
        "grid-column-end",
        "grid-row-start",
        "grid-row-end",
        "justify-items",
        "justify-self",
        "place-items",
        "place-self",
        "place-content",
        "box-sizing",
        "aspect-ratio"
    };

    private static readonly HashSet<string> ExtendedOnlyProperties = new HashSet<string>(StringComparer.Ordinal)
    {
        "display",
        "box-sizing",
        "aspect-ratio",
        "flex-wrap",
        "flex-shrink",
        "flex-basis",
        "align-self",
        "align-content",
        "order",
        "row-gap",
        "column-gap",
        "min-width",
        "max-width",
        "min-height",
        "max-height",
        "overflow",
        "overflow-x",
        "overflow-y",
        "position",
        "top",
        "right",
        "bottom",
        "left",
        "inset",
        "z-index",
        "grid-template-columns",
        "grid-template-rows",
        "grid-template-areas",
        "grid-auto-rows",
        "grid-auto-columns",
        "grid-auto-flow",
        "grid-area",
        "grid-column",
        "grid-row",
        "grid-column-start",
        "grid-column-end",
        "grid-row-start",
        "grid-row-end",
        "justify-items",
        "justify-self",
        "place-items",
        "place-self",
        "place-content"
    };

    private static readonly HashSet<string> BorderStyleKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "none",
        "hidden",
        "dotted",
        "dashed",
        "solid",
        "double",
        "groove",
        "ridge",
        "inset",
        "outset"
    };

    /// <summary>Returns all supported CSS property names in deterministic sorted order (used by LSP completions).</summary>
    public static IReadOnlyList<string> AllSupportedPropertyNames { get; } = BuildSortedPropertyList();

    private static string[] BuildSortedPropertyList()
    {
        var arr = new string[SupportedProperties.Count];
        SupportedProperties.CopyTo(arr);
        Array.Sort(arr, StringComparer.Ordinal);
        return arr;
    }

    public static bool IsSupportedProperty(string? propertyName)
    {
        if (string.IsNullOrWhiteSpace(propertyName)) return false;
        var p = propertyName!.Trim();
        if (p.Length > 2 && p[0] == '-' && p[1] == '-') return true; // CSS custom property (--*)
        return SupportedProperties.Contains(p.ToLowerInvariant());
    }

    public static bool IsCustomPropertyName(string? prop)
        => prop != null && prop.Length > 2 && prop[0] == '-' && prop[1] == '-';

    public static bool ContainsCssVarFunction(string? raw)
        => raw != null && raw.Contains("var(", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Validates every CSS declaration across <paramref name="rules"/> and emits <c>WOW011</c> Warning diagnostics
    /// for unknown/unsupported properties or unsupported static values.
    /// </summary>
    public static void ValidateDeclarations(IReadOnlyList<WowCssRule> rules, List<WowDiagnostic> diagnostics)
    {
        for (var i = 0; i < rules.Count; i++)
        {
            var rule = rules[i];
            for (var j = 0; j < rule.Declarations.Count; j++)
            {
                var decl = rule.Declarations[j];
                var prop = decl.Property.Trim().ToLowerInvariant();
                if (prop.Length == 0) continue;

                var propSpan = !decl.PropertySpan.IsEmpty ? decl.PropertySpan : decl.ValueSpan;
                var valSpan = !decl.ValueSpan.IsEmpty ? decl.ValueSpan : propSpan;

                if (IsCustomPropertyName(decl.Property.Trim()))
                {
                    continue;
                }

                if (!SupportedProperties.Contains(prop))
                {
                    diagnostics.Add(new WowDiagnostic(
                        "WOW011",
                        $"Unsupported CSS property '{decl.Property}' in selector '{rule.Selector}'.",
                        WowDiagnosticSeverity.Warning,
                        propSpan));
                    continue;
                }

                var raw = decl.RawValue.Trim();
                if (raw.Length == 0)
                {
                    if (prop == "font-family")
                    {
                        diagnostics.Add(new WowDiagnostic(
                            "WOW011",
                            $"Unsupported CSS value '' for property '{decl.Property}': expected a non-empty font family name or fallback list.",
                            WowDiagnosticSeverity.Warning,
                            valSpan));
                    }
                    continue;
                }

                if (IsSingleBraceExpression(raw) || ContainsCssVarFunction(raw))
                {
                    continue;
                }

                string? valueError = ValidateStaticValue(prop, raw);
                if (valueError != null)
                {
                    diagnostics.Add(new WowDiagnostic(
                        "WOW011",
                        $"Unsupported CSS value '{raw}' for property '{decl.Property}': {valueError}",
                        WowDiagnosticSeverity.Warning,
                        valSpan));
                }
            }
        }
    }

    /// <summary>
    /// Returns true when any rule in <paramref name="rules"/> requires <c>WowUI.Layout.LayoutStyleTable</c>
    /// extended layout properties beyond <c>WowUI.Style.StyleDeclaration</c>.
    /// </summary>
    public static bool RequiresExtendedLayout(IReadOnlyList<WowCssRule> rules)
    {
        for (var i = 0; i < rules.Count; i++)
        {
            var decls = rules[i].Declarations;
            for (var j = 0; j < decls.Count; j++)
            {
                if (DeclarationRequiresExtendedLayout(decls[j]))
                {
                    return true;
                }
            }
        }
        return false;
    }

    public static bool DeclarationRequiresExtendedLayout(WowCssDeclaration decl)
    {
        var prop = decl.Property.Trim().ToLowerInvariant();
        if (ExtendedOnlyProperties.Contains(prop))
        {
            return true;
        }

        var raw = decl.RawValue.Trim();
        var hasVar = ContainsCssVarFunction(raw);
        if (prop == "flex" || prop == "flex-flow")
        {
            return true;
        }

        if (prop == "flex-direction")
        {
            return hasVar
                || string.Equals(raw, "row-reverse", StringComparison.OrdinalIgnoreCase)
                || string.Equals(raw, "column-reverse", StringComparison.OrdinalIgnoreCase);
        }

        if (prop == "justify-content")
        {
            return hasVar
                || (!string.Equals(raw, "center", StringComparison.OrdinalIgnoreCase)
                    && TryMapJustifyContent(raw, out _));
        }

        if (prop == "align-items")
        {
            return hasVar
                || (!string.Equals(raw, "center", StringComparison.OrdinalIgnoreCase)
                    && TryMapAlignItems(raw, out _));
        }

        if (prop == "gap")
        {
            return hasVar || (!IsSingleBraceExpression(raw) && SplitTopLevelWhitespace(raw).Count == 2);
        }

        if (prop == "margin")
        {
            return hasVar || TryParseMarginAuto(raw, out _, out _);
        }

        if (prop == "margin-top" || prop == "margin-right" || prop == "margin-bottom" || prop == "margin-left")
        {
            return hasVar || string.Equals(raw, "auto", StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    public static bool DeclarationAppliesInExtendedLayout(WowCssDeclaration decl)
    {
        var prop = decl.Property.Trim().ToLowerInvariant();
        return ExtendedOnlyProperties.Contains(prop)
            || prop == "flex"
            || prop == "flex-flow"
            || prop == "flex-direction"
            || prop == "justify-content"
            || prop == "align-items"
            || prop == "gap"
            || prop == "margin"
            || prop == "margin-top"
            || prop == "margin-right"
            || prop == "margin-bottom"
            || prop == "margin-left";
    }

    // =========================================================================
    // Static Value Validation (WOW011 warnings)
    // =========================================================================

    private static string? ValidateStaticValue(string prop, string raw)
    {
        switch (prop)
        {
            case "display":
                return TryMapDisplay(raw, out _) ? null : "expected 'flex', 'inline-flex', 'grid', 'inline-grid', or 'none'.";
            case "box-sizing":
                return TryMapBoxSizing(raw, out _) ? null : "expected 'border-box' or 'content-box'.";
            case "aspect-ratio":
                return TryParseAspectRatio(raw, out _) ? null : "expected 'auto', a positive number, or '<width> / <height>'.";
            case "flex":
                return TryParseFlexShorthand(raw, out _, out _, out _) ? null : "expected 'none', 'auto', 'initial', or '<grow> [<shrink>] [<basis>]'.";
            case "flex-flow":
                return TryParseFlexFlowShorthand(raw, out _, out _) ? null : "expected '<flex-direction>' and/or '<flex-wrap>'.";
            case "flex-direction":
                return TryMapFlexDirection(raw, out _) ? null : "expected 'row', 'column', 'row-reverse', or 'column-reverse'.";
            case "flex-wrap":
                return TryMapFlexWrap(raw, out _) ? null : "expected 'nowrap', 'wrap', or 'wrap-reverse'.";
            case "flex-grow":
            case "flex-shrink":
                return TryParseNonNegativeNumber(raw, out _) ? null : "expected a non-negative number.";
            case "opacity":
                return CssValueParser.TryParseNumber(raw, out _) ? null : "expected a finite number (0 to 1).";
            case "width":
            case "height":
                return CssValueParser.TryParseLength(raw, out _) ? null : "expected a valid CSS length (px, %, em, rem, calc()) or 'auto'.";
            case "gap":
                return IsValidBoxLengthList(raw, minTokens: 1, maxTokens: 2, allowAuto: false)
                    ? null
                    : "expected 1 or 2 valid CSS length values (px, %, em, rem, calc()).";
            case "row-gap":
            case "column-gap":
            case "font-size":
            case "padding-top":
            case "padding-right":
            case "padding-bottom":
            case "padding-left":
            case "border-top-width":
            case "border-right-width":
            case "border-bottom-width":
            case "border-left-width":
            case "border-top-left-radius":
            case "border-top-right-radius":
            case "border-bottom-right-radius":
            case "border-bottom-left-radius":
            case "outline-width":
            case "outline-offset":
                return IsValidSingleLengthToken(raw, allowAuto: false, allowBorderWidthKeywords: prop.EndsWith("-width", StringComparison.Ordinal))
                    ? null
                    : "expected a valid CSS length value (px, %, em, rem, vw, vh, calc()).";
            case "border-radius":
                return IsValidBoxLengthList(raw, minTokens: 1, maxTokens: 4, allowAuto: false)
                    ? null
                    : "expected 1 to 4 valid CSS length values.";
            case "font-style":
                return TryMapFontStyle(raw, out _) ? null : "expected 'normal' or 'italic' (or 'oblique').";
            case "text-decoration":
            case "text-decoration-line":
                return TryParseTextDecoration(raw, out _, out _) ? null : "expected 'none' or combination of 'underline', 'overline', 'line-through' [and optional color].";
            case "text-decoration-color":
            case "outline-color":
                return IsValidColorOrCurrentColor(raw) ? null : "expected a valid CSS color.";
            case "text-transform":
                return TryMapTextTransform(raw, out _) ? null : "expected 'none', 'uppercase', 'lowercase', or 'capitalize'.";
            case "letter-spacing":
                return string.Equals(raw, "normal", StringComparison.OrdinalIgnoreCase) || IsValidSingleLengthToken(raw, allowAuto: false, allowBorderWidthKeywords: false)
                    ? null
                    : "expected 'normal' or a CSS length.";
            case "word-break":
                return TryMapWordBreak(raw, out _) ? null : "expected 'normal', 'break-all', or 'keep-all'.";
            case "overflow-wrap":
            case "word-wrap":
                return TryMapOverflowWrap(raw, out _) ? null : "expected 'normal', 'break-word', or 'anywhere'.";
            case "text-shadow":
                return TryParseTextShadow(raw, out _) ? null : "expected 'none' or '<offset-x> <offset-y> [blur] [color]'.";
            case "visibility":
                return TryMapVisibility(raw, out _) ? null : "expected 'visible' or 'hidden'.";
            case "pointer-events":
                return TryMapPointerEvents(raw, out _) ? null : "expected 'auto' or 'none'.";
            case "cursor":
                return TryMapCursor(raw, out _) ? null : "expected a valid CSS cursor keyword (e.g. 'pointer', 'default', 'text', 'not-allowed').";
            case "outline":
                return TryParseBorderShorthand(raw, out _, out _, out _, out _) ? null : "expected 'none' or '<width> <style> <color>'.";
            case "outline-style":
                return TryMapBorderStyle(raw, out _) ? null : "expected 'solid', 'dashed', 'dotted', 'double', or 'none'.";
            case "grid-template-areas":
                return TryValidateGridTemplateAreas(raw) ? null : "expected 'none' or quoted row templates of equal column counts.";
            case "grid-area":
                return TryParseGridArea(raw, out _, out _, out _, out _, out _) ? null : "expected a named grid area or '<row-start> [/ <col-start> [/ <row-end> [/ <col-end>]]]'.";
            case "place-items":
                return TryParsePlaceItems(raw, out _, out _) ? null : "expected 1 or 2 alignment values ('stretch', 'start', 'center', 'end', 'baseline').";
            case "place-self":
                return TryParsePlaceSelf(raw, out _, out _) ? null : "expected 1 or 2 self-alignment values ('auto', 'stretch', 'start', 'center', 'end', 'baseline').";
            case "place-content":
                return TryParsePlaceContent(raw, out _, out _) ? null : "expected 1 or 2 content alignment values.";
            case "margin-top":
            case "margin-right":
            case "margin-bottom":
            case "margin-left":
                return IsValidSingleLengthToken(raw, allowAuto: true, allowBorderWidthKeywords: false)
                    ? null
                    : "expected a valid CSS length value (px, %, em, rem, calc()) or 'auto'.";
            case "padding":
                return IsValidBoxLengthList(raw, minTokens: 1, maxTokens: 4, allowAuto: false)
                    ? null
                    : "expected 1 to 4 valid CSS length values (px, %, em, rem, calc()).";
            case "margin":
                return IsValidBoxLengthList(raw, minTokens: 1, maxTokens: 4, allowAuto: true)
                    ? null
                    : "expected 1 to 4 valid CSS length values (px, %, em, rem, calc()) or 'auto'.";
            case "border-width":
                return IsValidBoxLengthList(raw, minTokens: 1, maxTokens: 4, allowAuto: false, allowBorderWidthKeywords: true)
                    ? null
                    : "expected 1 to 4 valid CSS border width values (px, %, em, rem, thin, medium, thick).";
            case "border-style":
                return TryParseBorderStyleShorthand(raw, out _)
                    ? null
                    : "expected 1 to 4 valid CSS border styles ('solid', 'dashed', 'dotted', 'double', 'none', 'hidden').";
            case "border-top-style":
            case "border-right-style":
            case "border-bottom-style":
            case "border-left-style":
                return TryMapBorderStyle(raw, out _)
                    ? null
                    : "expected 'solid', 'dashed', 'dotted', 'double', 'none', or 'hidden'.";
            case "color":
            case "background-color":
            case "border-color":
            case "border-top-color":
            case "border-right-color":
            case "border-bottom-color":
            case "border-left-color":
                return IsValidColorOrCurrentColor(raw) ? null : "expected a valid CSS color (#hex, rgb/rgba, hsl/hsla, named color, or 'currentColor').";
            case "font-weight":
                return CssValueParser.TryParseFontWeight(raw, out _) ? null : "expected 'normal', 'bold', 'bolder', 'lighter', or a weight between 1 and 1000.";
            case "line-height":
                return CssValueParser.TryParseLineHeight(raw, out _, out _) ? null : "expected 'normal', a non-negative number, or a length (px, %, em, rem).";
            case "justify-content":
                return TryMapJustifyContent(raw, out _) ? null : "expected 'flex-start', 'start', 'center', 'flex-end', 'end', 'space-between', 'space-around', or 'space-evenly'.";
            case "align-items":
            case "justify-items":
                return TryMapAlignItems(raw, out _) ? null : "expected 'stretch', 'flex-start', 'start', 'center', 'flex-end', 'end', or 'baseline'.";
            case "align-self":
            case "justify-self":
                return TryMapAlignSelf(raw, out _) ? null : "expected 'auto', 'stretch', 'flex-start', 'start', 'center', 'flex-end', 'end', or 'baseline'.";
            case "align-content":
                return TryMapAlignContent(raw, out _) ? null : "expected 'stretch', 'flex-start', 'start', 'center', 'flex-end', 'end', 'space-between', 'space-around', or 'space-evenly'.";
            case "overflow":
                return TryMapOverflowShorthand(raw, out _, out _) ? null : "expected 'visible', 'hidden', 'scroll', or 'auto' (1 or 2 values).";
            case "overflow-x":
            case "overflow-y":
                return TryMapOverflow(raw, out _) ? null : "expected 'visible', 'hidden', 'scroll', or 'auto'.";
            case "position":
                return TryMapPosition(raw, out _) ? null : "expected 'static', 'relative', 'absolute', 'fixed', or 'sticky'.";
            case "grid-auto-flow":
                return TryMapGridAutoFlow(raw, out _) ? null : "expected 'row', 'column', 'dense', 'row dense', or 'column dense'.";
            case "min-width":
            case "min-height":
            case "flex-basis":
            case "top":
            case "right":
            case "bottom":
            case "left":
                return TryParseLayoutLength(raw, allowNoneAsAuto: false, out _) ? null : "expected a px/percent length or 'auto'.";
            case "max-width":
            case "max-height":
                return TryParseLayoutLength(raw, allowNoneAsAuto: true, out _) ? null : "expected a px/percent length, 'none', or 'auto'.";
            case "inset":
                return TryParseInsetShorthand(raw, out _) ? null : "expected 1 to 4 px/percent/'auto' values.";
            case "z-index":
                return string.Equals(raw, "auto", StringComparison.OrdinalIgnoreCase) || TryParseInt(raw, out _)
                    ? null
                    : "expected an integer or 'auto'.";
            case "order":
                return TryParseInt(raw, out _) ? null : "expected an integer.";
            case "grid-template-columns":
            case "grid-template-rows":
                return TryParseGridTemplateTracks(raw, out _, out _) ? null : "expected a valid CSS Grid track list (px, %, fr, auto, minmax(), repeat(), or 'none').";
            case "grid-auto-rows":
            case "grid-auto-columns":
                return TryParseGridTrackSize(raw, out _) ? null : "expected a valid CSS Grid track size (px, %, fr, auto, or minmax()).";
            case "grid-column":
            case "grid-row":
                return TryParseGridAxisShorthand(raw, out _, out _) ? null : "expected '<line>', 'span <n>', or '<start> / <end>'.";
            case "grid-column-start":
            case "grid-column-end":
            case "grid-row-start":
            case "grid-row-end":
                return TryParseGridLinePlacement(raw, out _) ? null : "expected 'auto', a non-zero line integer, or 'span <n>'.";
            case "border":
            case "border-top":
            case "border-right":
            case "border-bottom":
            case "border-left":
                return TryParseBorderShorthand(raw, out _, out _, out _, out _) ? null : "expected '<width> <style> <color>' or 'none'.";
            case "background":
                if (string.Equals(raw, "none", StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }
                if (IsGradientFunction(raw))
                {
                    return TryParseBackgroundGradient(raw, out _) ? null : "expected a valid 'linear-gradient(...)' or 'radial-gradient(...)' expression.";
                }
                return IsValidColorOrCurrentColor(raw) ? null : "expected a valid CSS color, 'none', 'linear-gradient(...)', or 'radial-gradient(...)'.";
            case "background-image":
                return string.Equals(raw, "none", StringComparison.OrdinalIgnoreCase)
                    || TryParseBackgroundGradient(raw, out _)
                    ? null
                    : "expected 'none', 'linear-gradient(...)', or 'radial-gradient(...)'.";
            case "text-align":
                return TryMapTextAlign(raw, out _) ? null : "expected 'left', 'center', 'right', 'start', 'end', or 'justify'.";
            case "white-space":
                return TryMapWhiteSpace(raw, out _) ? null : "expected 'normal', 'nowrap', 'pre', 'pre-wrap', or 'pre-line'.";
            case "text-overflow":
                return TryMapTextOverflow(raw, out _) ? null : "expected 'clip' or 'ellipsis'.";
            case "box-shadow":
                return TryParseBoxShadow(raw, out _, out _) ? null : "expected 'none' or 1-3 '<offset-x> <offset-y> [blur [spread]] [color] [inset]' layers.";
            case "transform":
                return TryParseTransform(raw, out _) ? null : "expected 'none' or one or more 2D transform functions (translate*, scale*, rotate, skew*, matrix).";
            case "transform-origin":
                return TryParseTransformOrigin(raw, out _, out _) ? null : "expected 1 or 2 transform-origin keywords/percentages (e.g. 'center', 'top left', '50% 0%').";
            case "transition":
                return TryParseTransitionShorthand(raw) ? null : "expected 'none' or comma-separated '<property> <duration> [<easing>] [<delay>]'.";
            case "transition-property":
                return TryParseTransitionPropertyList(raw, out _) ? null : "expected 'none', 'all', or comma-separated animatable property names.";
            case "transition-duration":
            case "animation-duration":
                return TryParseTimeMs(raw, out var durMs) && durMs >= 0f ? null : "expected a non-negative time in 'ms' or 's' (e.g. '200ms', '0.3s').";
            case "transition-delay":
            case "animation-delay":
                return TryParseTimeMs(raw, out _) ? null : "expected a time in 'ms' or 's' (e.g. '50ms', '0.1s').";
            case "transition-timing-function":
            case "animation-timing-function":
                return TryParseEasingExpr(raw, out _) ? null : "expected a valid CSS easing ('linear', 'ease', 'ease-in', 'ease-out', 'ease-in-out', 'cubic-bezier(...)', or 'steps(...)').";
            case "animation":
                return TryParseAnimationShorthand(raw) ? null : "expected 'none' or '<name> <duration> [<easing>] [<delay>] [<iteration-count>] [<direction>] [<fill-mode>] [<play-state>]'.";
            case "animation-name":
                return raw.Length > 0 ? null : "expected 'none' or a @keyframes identifier.";
            case "animation-iteration-count":
                return TryParseAnimationIterationCount(raw, out _) ? null : "expected 'infinite' or a non-negative number.";
            case "animation-direction":
                return TryMapAnimationDirection(raw, out _) ? null : "expected 'normal', 'reverse', 'alternate', or 'alternate-reverse'.";
            case "animation-fill-mode":
                return TryMapAnimationFillMode(raw, out _) ? null : "expected 'none', 'forwards', 'backwards', or 'both'.";
            case "animation-play-state":
                return TryMapAnimationPlayState(raw, out _) ? null : "expected 'running' or 'paused'.";
            case "font-family":
                return TryParseFontFamily(raw, out _) ? null : "expected a non-empty font family name or comma-separated fallback list.";
            case "direction":
                return TryMapDirection(raw, out _) ? null : "expected 'ltr' or 'rtl'.";
            default:
                return null;
        }
    }

    // =========================================================================
    // Font-Family Parser & Validator
    // =========================================================================

    /// <summary>
    /// Validates and normalizes a static CSS <c>font-family</c> declaration value
    /// (e.g. <c>"Segoe UI"</c>, <c>'FluentIcons'</c>, <c>monospace</c>, <c>"Inter", sans-serif</c>)
    /// into a clean comma-separated family list without outer quotes.
    /// </summary>
    public static bool TryParseFontFamily(string raw, out string normalizedFamily)
    {
        normalizedFamily = string.Empty;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        var trimmed = raw.Trim();
        var segments = SplitTopLevelCommas(trimmed);
        if (segments.Count == 0) return false;

        var cleaned = new List<string>(segments.Count);
        for (var i = 0; i < segments.Count; i++)
        {
            var seg = segments[i].Trim();
            if (seg.Length == 0) return false;

            if (seg[0] == '"' || seg[0] == '\'')
            {
                if (!TryUnescapeQuotedFontName(seg, seg[0], out var inner))
                {
                    return false;
                }
                cleaned.Add(inner);
            }
            else
            {
                // Unquoted CSS family names cannot contain stray quotes or block/statement delimiters.
                for (var c = 0; c < seg.Length; c++)
                {
                    var ch = seg[c];
                    if (ch == '"' || ch == '\'' || ch == ';' || ch == '{' || ch == '}')
                    {
                        return false;
                    }
                }
                cleaned.Add(seg);
            }
        }

        normalizedFamily = cleaned.Count == 1 ? cleaned[0] : string.Join(", ", cleaned);
        return normalizedFamily.Length > 0;
    }

    private static bool TryUnescapeQuotedFontName(string seg, char quote, out string inner)
    {
        inner = string.Empty;
        if (seg.Length < 2 || seg[0] != quote || seg[seg.Length - 1] != quote)
        {
            return false;
        }

        var sb = new StringBuilder(seg.Length - 2);
        for (var i = 1; i < seg.Length - 1; i++)
        {
            var ch = seg[i];
            if (ch == '\\')
            {
                if (i + 1 >= seg.Length - 1)
                {
                    return false;
                }
                sb.Append(seg[++i]);
                continue;
            }
            if (ch == quote)
            {
                return false;
            }
            sb.Append(ch);
        }

        inner = sb.ToString().Trim();
        return inner.Length > 0;
    }

    // =========================================================================
    // Keyword Enum Mappers
    // =========================================================================

    /// <summary>Maps a CSS <c>direction</c> keyword (<c>ltr</c> or <c>rtl</c>) to its fully-qualified <c>WowUI.Core.LayoutDirection</c> expression.</summary>
    public static bool TryMapDirection(string raw, out string enumExpr)
    {
        if (string.Equals(raw, "ltr", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Core.LayoutDirection.Ltr";
            return true;
        }
        if (string.Equals(raw, "rtl", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Core.LayoutDirection.Rtl";
            return true;
        }
        enumExpr = string.Empty;
        return false;
    }

    /// <summary>Maps a CSS <c>text-align</c> keyword to its <c>WowUI.Style.CssTextAlign</c> expression.</summary>
    public static bool TryMapTextAlign(string raw, out string enumExpr)
    {
        if (string.Equals(raw, "left", StringComparison.OrdinalIgnoreCase)) { enumExpr = "global::WowUI.Style.CssTextAlign.Left"; return true; }
        if (string.Equals(raw, "center", StringComparison.OrdinalIgnoreCase)) { enumExpr = "global::WowUI.Style.CssTextAlign.Center"; return true; }
        if (string.Equals(raw, "right", StringComparison.OrdinalIgnoreCase)) { enumExpr = "global::WowUI.Style.CssTextAlign.Right"; return true; }
        if (string.Equals(raw, "start", StringComparison.OrdinalIgnoreCase)) { enumExpr = "global::WowUI.Style.CssTextAlign.Start"; return true; }
        if (string.Equals(raw, "end", StringComparison.OrdinalIgnoreCase)) { enumExpr = "global::WowUI.Style.CssTextAlign.End"; return true; }
        if (string.Equals(raw, "justify", StringComparison.OrdinalIgnoreCase)) { enumExpr = "global::WowUI.Style.CssTextAlign.Justify"; return true; }
        enumExpr = string.Empty;
        return false;
    }

    /// <summary>Maps a CSS <c>white-space</c> keyword to its <c>WowUI.Style.CssWhiteSpace</c> expression.</summary>
    public static bool TryMapWhiteSpace(string raw, out string enumExpr)
    {
        if (string.Equals(raw, "normal", StringComparison.OrdinalIgnoreCase)) { enumExpr = "global::WowUI.Style.CssWhiteSpace.Normal"; return true; }
        if (string.Equals(raw, "nowrap", StringComparison.OrdinalIgnoreCase)) { enumExpr = "global::WowUI.Style.CssWhiteSpace.NoWrap"; return true; }
        if (string.Equals(raw, "pre", StringComparison.OrdinalIgnoreCase)) { enumExpr = "global::WowUI.Style.CssWhiteSpace.Pre"; return true; }
        if (string.Equals(raw, "pre-wrap", StringComparison.OrdinalIgnoreCase)) { enumExpr = "global::WowUI.Style.CssWhiteSpace.PreWrap"; return true; }
        if (string.Equals(raw, "pre-line", StringComparison.OrdinalIgnoreCase)) { enumExpr = "global::WowUI.Style.CssWhiteSpace.PreLine"; return true; }
        enumExpr = string.Empty;
        return false;
    }

    /// <summary>Maps a CSS <c>text-overflow</c> keyword to its <c>WowUI.Style.CssTextOverflow</c> expression.</summary>
    public static bool TryMapTextOverflow(string raw, out string enumExpr)
    {
        if (string.Equals(raw, "clip", StringComparison.OrdinalIgnoreCase)) { enumExpr = "global::WowUI.Style.CssTextOverflow.Clip"; return true; }
        if (string.Equals(raw, "ellipsis", StringComparison.OrdinalIgnoreCase)) { enumExpr = "global::WowUI.Style.CssTextOverflow.Ellipsis"; return true; }
        enumExpr = string.Empty;
        return false;
    }

    /// <summary>Returns <see langword="true"/> when <paramref name="raw"/> starts with a CSS linear/radial gradient function.</summary>
    public static bool IsGradientFunction(string raw)
    {
        var t = raw.Trim();
        return t.StartsWith("linear-gradient(", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("repeating-linear-gradient(", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("radial-gradient(", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("repeating-radial-gradient(", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Validates a CSS <c>linear-gradient(...)</c> / <c>radial-gradient(...)</c> declaration (including interpolated
    /// <c>{token.*}</c> color slots) and formats a C# string expression for <c>RuleBuilder.BackgroundGradient(...)</c>.
    /// </summary>
    public static bool TryParseBackgroundGradient(string raw, out string emittedStringExpr)
    {
        emittedStringExpr = string.Empty;
        var t = raw.Trim();
        if (string.Equals(t, "none", StringComparison.OrdinalIgnoreCase))
        {
            emittedStringExpr = "null";
            return true;
        }

        if (!IsGradientFunction(t) || t[t.Length - 1] != ')')
        {
            return false;
        }

        var openIdx = t.IndexOf('(');
        if (openIdx < 0 || openIdx >= t.Length - 2)
        {
            return false;
        }

        // Verify balanced parentheses and braces across the entire gradient call.
        var parenDepth = 0;
        var braceDepth = 0;
        var hasInterpolation = false;
        for (var i = openIdx; i < t.Length; i++)
        {
            var ch = t[i];
            if (ch == '{') { braceDepth++; hasInterpolation = true; }
            else if (ch == '}') { braceDepth--; if (braceDepth < 0) return false; }
            else if (braceDepth == 0)
            {
                if (ch == '(') parenDepth++;
                else if (ch == ')')
                {
                    parenDepth--;
                    if (parenDepth < 0) return false;
                    if (parenDepth == 0 && i != t.Length - 1) return false;
                }
            }
        }
        if (parenDepth != 0 || braceDepth != 0)
        {
            return false;
        }

        var inner = t.Substring(openIdx + 1, t.Length - openIdx - 2).Trim();
        var args = SplitTopLevelCommas(inner);
        if (args.Count < 2)
        {
            return false;
        }

        if (!hasInterpolation)
        {
            emittedStringExpr = "\"" + EscapeCSharpString(t) + "\"";
            return true;
        }

        // Build C# string interpolation formatting each {expr} via CssValueFormatter.FormatColor(...)
        var sb = new StringBuilder(t.Length + 64);
        sb.Append("$\"");
        var pos = 0;
        while (pos < t.Length)
        {
            var ch = t[pos];
            if (ch == '{')
            {
                var end = pos + 1;
                var depth = 1;
                while (end < t.Length && depth > 0)
                {
                    if (t[end] == '{') depth++;
                    else if (t[end] == '}') depth--;
                    end++;
                }
                if (depth != 0) return false;
                var expr = t.Substring(pos + 1, end - pos - 2).Trim();
                if (expr.Length == 0) return false;
                sb.Append("{(global::WowUI.Style.CssValueFormatter.FormatColor(").Append(expr).Append("))}");
                pos = end;
                continue;
            }
            if (ch == '\\') sb.Append("\\\\");
            else if (ch == '"') sb.Append("\\\"");
            else if (ch == '}') sb.Append("}}");
            else sb.Append(ch);
            pos++;
        }
        sb.Append('"');
        emittedStringExpr = sb.ToString();
        return true;
    }

    private static string EscapeCSharpString(string value)
    {
        var sb = new StringBuilder(value.Length + 8);
        for (var i = 0; i < value.Length; i++)
        {
            var ch = value[i];
            if (ch == '\\') sb.Append("\\\\");
            else if (ch == '"') sb.Append("\\\"");
            else if (ch == '\r') sb.Append("\\r");
            else if (ch == '\n') sb.Append("\\n");
            else sb.Append(ch);
        }
        return sb.ToString();
    }

    public static bool TryMapBoxSizing(string raw, out string enumExpr)
    {
        if (string.Equals(raw, "border-box", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.LayoutBoxSizing.BorderBox";
            return true;
        }
        if (string.Equals(raw, "content-box", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.LayoutBoxSizing.ContentBox";
            return true;
        }
        enumExpr = string.Empty;
        return false;
    }

    public static bool TryParseAspectRatio(string raw, out float ratio)
    {
        ratio = 0f;
        var t = raw.Trim();
        if (t.Length == 0) return false;
        if (string.Equals(t, "auto", StringComparison.OrdinalIgnoreCase))
        {
            ratio = 0f;
            return true;
        }

        // Strip optional leading/trailing 'auto' keyword (e.g. "auto 16 / 9")
        if (t.StartsWith("auto ", StringComparison.OrdinalIgnoreCase)) t = t.Substring(5).Trim();
        else if (t.EndsWith(" auto", StringComparison.OrdinalIgnoreCase)) t = t.Substring(0, t.Length - 5).Trim();

        var slash = t.IndexOf('/');
        if (slash >= 0)
        {
            var left = t.Substring(0, slash).Trim();
            var right = t.Substring(slash + 1).Trim();
            if (CssValueParser.TryParseNumber(left, out var w) && CssValueParser.TryParseNumber(right, out var h) && w > 0f && h > 0f)
            {
                ratio = w / h;
                return !float.IsNaN(ratio) && !float.IsInfinity(ratio) && ratio > 0f;
            }
            return false;
        }

        if (CssValueParser.TryParseNumber(t, out var single) && single > 0f)
        {
            ratio = single;
            return true;
        }
        return false;
    }

    public static bool TryMapDisplay(string raw, out string enumExpr)
    {
        if (string.Equals(raw, "flex", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(raw, "inline-flex", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.LayoutDisplayMode.Flex";
            return true;
        }
        if (string.Equals(raw, "grid", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(raw, "inline-grid", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.LayoutDisplayMode.Grid";
            return true;
        }
        if (string.Equals(raw, "none", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.LayoutDisplayMode.None";
            return true;
        }
        enumExpr = string.Empty;
        return false;
    }

    /// <summary>Maps a CSS <c>border-style</c> keyword to its canonical <c>CssBorderStyle</c> enum member name.</summary>
    public static bool TryMapBorderStyleName(string raw, out string memberName)
    {
        var t = raw.Trim();
        if (string.Equals(t, "solid", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(t, "groove", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(t, "ridge", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(t, "inset", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(t, "outset", StringComparison.OrdinalIgnoreCase))
        {
            memberName = "Solid";
            return true;
        }
        if (string.Equals(t, "dashed", StringComparison.OrdinalIgnoreCase))
        {
            memberName = "Dashed";
            return true;
        }
        if (string.Equals(t, "dotted", StringComparison.OrdinalIgnoreCase))
        {
            memberName = "Dotted";
            return true;
        }
        if (string.Equals(t, "double", StringComparison.OrdinalIgnoreCase))
        {
            memberName = "Double";
            return true;
        }
        if (string.Equals(t, "none", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(t, "hidden", StringComparison.OrdinalIgnoreCase))
        {
            memberName = "None";
            return true;
        }
        memberName = string.Empty;
        return false;
    }

    public static bool TryMapBorderStyle(string raw, out string enumExpr)
    {
        if (TryMapBorderStyleName(raw, out var name))
        {
            enumExpr = "global::WowUI.Style.CssBorderStyle." + name;
            return true;
        }
        enumExpr = string.Empty;
        return false;
    }

    /// <summary>Parses CSS <c>border-style</c> shorthand (1 to 4 side styles).</summary>
    public static bool TryParseBorderStyleShorthand(string raw, out List<string> enumExprs)
    {
        enumExprs = new List<string>(4);
        var parts = SplitTopLevelWhitespace(raw);
        if (parts.Count < 1 || parts.Count > 4) return false;
        for (var i = 0; i < parts.Count; i++)
        {
            if (!TryMapBorderStyle(parts[i], out var e))
            {
                enumExprs.Clear();
                return false;
            }
            enumExprs.Add(e);
        }
        return true;
    }

    /// <summary>Parses CSS <c>flex-flow</c> shorthand into raw direction and wrap tokens (either or both, any order).</summary>
    public static bool TryParseFlexFlowTokens(string raw, out string? directionToken, out string? wrapToken)
    {
        directionToken = null;
        wrapToken = null;
        var parts = SplitTopLevelWhitespace(raw);
        if (parts.Count < 1 || parts.Count > 2) return false;
        for (var i = 0; i < parts.Count; i++)
        {
            var tok = parts[i];
            if (TryMapFlexDirection(tok, out _))
            {
                if (directionToken != null) return false;
                directionToken = tok;
                continue;
            }
            if (TryMapFlexWrap(tok, out _))
            {
                if (wrapToken != null) return false;
                wrapToken = tok;
                continue;
            }
            return false;
        }
        return directionToken != null || wrapToken != null;
    }

    /// <summary>Parses CSS <c>flex-flow</c> shorthand into C# enum expressions.</summary>
    public static bool TryParseFlexFlowShorthand(string raw, out string? directionExpr, out string? wrapExpr)
    {
        directionExpr = null;
        wrapExpr = null;
        if (!TryParseFlexFlowTokens(raw, out var dirTok, out var wrapTok)) return false;
        if (dirTok != null) TryMapFlexDirection(dirTok, out directionExpr);
        if (wrapTok != null) TryMapFlexWrap(wrapTok, out wrapExpr);
        return true;
    }

    /// <summary>
    /// Parses CSS <c>flex</c> shorthand (<c>none</c>, <c>auto</c>, <c>initial</c>, 1-3 tokens) into raw
    /// <c>flex-grow</c>, <c>flex-shrink</c>, and <c>flex-basis</c> token strings shared by Compiler, HotReload, Preview, and DevTools.
    /// </summary>
    public static bool TryParseFlexShorthandTokens(string raw, out string growRaw, out string shrinkRaw, out string basisRaw)
    {
        growRaw = string.Empty;
        shrinkRaw = string.Empty;
        basisRaw = string.Empty;

        var t = raw.Trim();
        if (t.Length == 0) return false;

        if (string.Equals(t, "none", StringComparison.OrdinalIgnoreCase))
        {
            growRaw = "0"; shrinkRaw = "0"; basisRaw = "auto";
            return true;
        }
        if (string.Equals(t, "auto", StringComparison.OrdinalIgnoreCase))
        {
            growRaw = "1"; shrinkRaw = "1"; basisRaw = "auto";
            return true;
        }
        if (string.Equals(t, "initial", StringComparison.OrdinalIgnoreCase))
        {
            growRaw = "0"; shrinkRaw = "1"; basisRaw = "auto";
            return true;
        }

        var parts = SplitTopLevelWhitespace(t);
        if (parts.Count == 1)
        {
            var p0 = parts[0];
            if (IsSingleBraceExpression(p0) || TryParseNonNegativeNumber(p0, out _))
            {
                growRaw = p0; shrinkRaw = "1"; basisRaw = "0px";
                return true;
            }
            if (TryParseLayoutLength(p0, allowNoneAsAuto: false, out _))
            {
                growRaw = "1"; shrinkRaw = "1"; basisRaw = p0;
                return true;
            }
            return false;
        }

        if (parts.Count == 2)
        {
            var p0 = parts[0];
            var p1 = parts[1];
            if (!IsSingleBraceExpression(p0) && !TryParseNonNegativeNumber(p0, out _))
            {
                return false;
            }
            if (TryParseNonNegativeNumber(p1, out _))
            {
                growRaw = p0; shrinkRaw = p1; basisRaw = "0px";
                return true;
            }
            if (TryParseLayoutLength(p1, allowNoneAsAuto: false, out _))
            {
                growRaw = p0; shrinkRaw = "1"; basisRaw = p1;
                return true;
            }
            return false;
        }

        if (parts.Count == 3)
        {
            var p0 = parts[0];
            var p1 = parts[1];
            var p2 = parts[2];
            if ((!IsSingleBraceExpression(p0) && !TryParseNonNegativeNumber(p0, out _)) ||
                (!IsSingleBraceExpression(p1) && !TryParseNonNegativeNumber(p1, out _)) ||
                !TryParseLayoutLength(p2, allowNoneAsAuto: false, out _))
            {
                return false;
            }
            growRaw = p0; shrinkRaw = p1; basisRaw = p2;
            return true;
        }

        return false;
    }

    /// <summary>Parses CSS <c>flex</c> shorthand into C# expressions for grow, shrink, and LayoutLength basis.</summary>
    public static bool TryParseFlexShorthand(string raw, out string growExpr, out string shrinkExpr, out string basisExpr)
    {
        growExpr = string.Empty;
        shrinkExpr = string.Empty;
        basisExpr = string.Empty;
        if (!TryParseFlexShorthandTokens(raw, out var gRaw, out var sRaw, out var bRaw)) return false;

        growExpr = IsSingleBraceExpression(gRaw) ? $"(float)({UnwrapBraces(gRaw)})" : FormatFloat(float.Parse(gRaw, NumberStyles.Float, CultureInfo.InvariantCulture));
        shrinkExpr = IsSingleBraceExpression(sRaw) ? $"(float)({UnwrapBraces(sRaw)})" : FormatFloat(float.Parse(sRaw, NumberStyles.Float, CultureInfo.InvariantCulture));
        return TryParseLayoutLength(bRaw, allowNoneAsAuto: false, out basisExpr);
    }

    /// <summary>Maps a single-side <c>margin-{top,right,bottom,left}</c> property to its <c>AutoMarginEdges</c> flag.</summary>
    public static bool TryMapMarginSideEdgeFlag(string prop, out string edgeFlagExpr)
    {
        switch (prop)
        {
            case "margin-top": edgeFlagExpr = "global::WowUI.Layout.AutoMarginEdges.Top"; return true;
            case "margin-right": edgeFlagExpr = "global::WowUI.Layout.AutoMarginEdges.Right"; return true;
            case "margin-bottom": edgeFlagExpr = "global::WowUI.Layout.AutoMarginEdges.Bottom"; return true;
            case "margin-left": edgeFlagExpr = "global::WowUI.Layout.AutoMarginEdges.Left"; return true;
            default: edgeFlagExpr = string.Empty; return false;
        }
    }

    public static bool TryMapFlexDirection(string raw, out string enumExpr)
    {
        if (string.Equals(raw, "column", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.FlexDirection.Column";
            return true;
        }
        if (string.Equals(raw, "row", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.FlexDirection.Row";
            return true;
        }
        if (string.Equals(raw, "column-reverse", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.FlexDirection.ColumnReverse";
            return true;
        }
        if (string.Equals(raw, "row-reverse", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.FlexDirection.RowReverse";
            return true;
        }
        enumExpr = string.Empty;
        return false;
    }

    public static bool TryMapFlexWrap(string raw, out string enumExpr)
    {
        if (string.Equals(raw, "nowrap", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.FlexWrap.NoWrap";
            return true;
        }
        if (string.Equals(raw, "wrap", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.FlexWrap.Wrap";
            return true;
        }
        if (string.Equals(raw, "wrap-reverse", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.FlexWrap.WrapReverse";
            return true;
        }
        enumExpr = string.Empty;
        return false;
    }

    public static bool TryMapJustifyContent(string raw, out string enumExpr)
    {
        if (string.Equals(raw, "flex-start", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(raw, "start", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.JustifyContent.Start";
            return true;
        }
        if (string.Equals(raw, "center", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.JustifyContent.Center";
            return true;
        }
        if (string.Equals(raw, "flex-end", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(raw, "end", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.JustifyContent.End";
            return true;
        }
        if (string.Equals(raw, "space-between", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.JustifyContent.SpaceBetween";
            return true;
        }
        if (string.Equals(raw, "space-around", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.JustifyContent.SpaceAround";
            return true;
        }
        if (string.Equals(raw, "space-evenly", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.JustifyContent.SpaceEvenly";
            return true;
        }
        enumExpr = string.Empty;
        return false;
    }

    public static bool TryMapAlignItems(string raw, out string enumExpr)
    {
        if (string.Equals(raw, "stretch", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.AlignItems.Stretch";
            return true;
        }
        if (string.Equals(raw, "flex-start", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(raw, "start", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.AlignItems.Start";
            return true;
        }
        if (string.Equals(raw, "center", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.AlignItems.Center";
            return true;
        }
        if (string.Equals(raw, "flex-end", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(raw, "end", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.AlignItems.End";
            return true;
        }
        if (string.Equals(raw, "baseline", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.AlignItems.Baseline";
            return true;
        }
        enumExpr = string.Empty;
        return false;
    }

    public static bool TryMapAlignSelf(string raw, out string enumExpr)
    {
        if (string.Equals(raw, "auto", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.AlignSelf.Auto";
            return true;
        }
        if (string.Equals(raw, "stretch", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.AlignSelf.Stretch";
            return true;
        }
        if (string.Equals(raw, "flex-start", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(raw, "start", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.AlignSelf.Start";
            return true;
        }
        if (string.Equals(raw, "center", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.AlignSelf.Center";
            return true;
        }
        if (string.Equals(raw, "flex-end", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(raw, "end", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.AlignSelf.End";
            return true;
        }
        if (string.Equals(raw, "baseline", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.AlignSelf.Baseline";
            return true;
        }
        enumExpr = string.Empty;
        return false;
    }

    public static bool TryMapAlignContent(string raw, out string enumExpr)
    {
        if (string.Equals(raw, "stretch", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.AlignContent.Stretch";
            return true;
        }
        if (string.Equals(raw, "flex-start", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(raw, "start", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.AlignContent.Start";
            return true;
        }
        if (string.Equals(raw, "center", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.AlignContent.Center";
            return true;
        }
        if (string.Equals(raw, "flex-end", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(raw, "end", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.AlignContent.End";
            return true;
        }
        if (string.Equals(raw, "space-between", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.AlignContent.SpaceBetween";
            return true;
        }
        if (string.Equals(raw, "space-around", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.AlignContent.SpaceAround";
            return true;
        }
        if (string.Equals(raw, "space-evenly", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.AlignContent.SpaceEvenly";
            return true;
        }
        enumExpr = string.Empty;
        return false;
    }

    public static bool TryMapOverflow(string raw, out string enumExpr)
    {
        if (string.Equals(raw, "visible", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.OverflowMode.Visible";
            return true;
        }
        if (string.Equals(raw, "hidden", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(raw, "clip", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.OverflowMode.Hidden";
            return true;
        }
        if (string.Equals(raw, "scroll", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(raw, "auto", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.OverflowMode.Scroll";
            return true;
        }
        enumExpr = string.Empty;
        return false;
    }

    public static bool TryMapOverflowShorthand(string raw, out string xExpr, out string yExpr)
    {
        xExpr = string.Empty;
        yExpr = string.Empty;
        var parts = SplitTopLevelWhitespace(raw);
        if (parts.Count == 1)
        {
            if (TryMapOverflow(parts[0], out var mode))
            {
                xExpr = mode;
                yExpr = mode;
                return true;
            }
            return false;
        }
        if (parts.Count == 2)
        {
            return TryMapOverflow(parts[0], out xExpr) && TryMapOverflow(parts[1], out yExpr);
        }
        return false;
    }

    public static bool TryMapPosition(string raw, out string enumExpr)
    {
        if (string.Equals(raw, "static", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.PositionType.Static";
            return true;
        }
        if (string.Equals(raw, "relative", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.PositionType.Relative";
            return true;
        }
        if (string.Equals(raw, "absolute", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.PositionType.Absolute";
            return true;
        }
        if (string.Equals(raw, "fixed", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.PositionType.Fixed";
            return true;
        }
        if (string.Equals(raw, "sticky", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.PositionType.Sticky";
            return true;
        }
        enumExpr = string.Empty;
        return false;
    }

    public static bool TryMapGridAutoFlow(string raw, out string enumExpr)
    {
        var parts = SplitTopLevelWhitespace(raw);
        if (parts.Count == 1)
        {
            if (string.Equals(parts[0], "row", StringComparison.OrdinalIgnoreCase)) { enumExpr = "global::WowUI.Layout.GridAutoFlow.Row"; return true; }
            if (string.Equals(parts[0], "column", StringComparison.OrdinalIgnoreCase)) { enumExpr = "global::WowUI.Layout.GridAutoFlow.Column"; return true; }
            if (string.Equals(parts[0], "dense", StringComparison.OrdinalIgnoreCase)) { enumExpr = "global::WowUI.Layout.GridAutoFlow.RowDense"; return true; }
        }
        else if (parts.Count == 2)
        {
            var a = parts[0].ToLowerInvariant();
            var b = parts[1].ToLowerInvariant();
            if ((a == "row" && b == "dense") || (a == "dense" && b == "row")) { enumExpr = "global::WowUI.Layout.GridAutoFlow.RowDense"; return true; }
            if ((a == "column" && b == "dense") || (a == "dense" && b == "column")) { enumExpr = "global::WowUI.Layout.GridAutoFlow.ColumnDense"; return true; }
        }
        enumExpr = string.Empty;
        return false;
    }

    public static bool TryMapFontStyle(string raw, out string enumExpr)
    {
        var t = raw.Trim().ToLowerInvariant();
        if (t == "normal") { enumExpr = "global::WowUI.Style.CssFontStyle.Normal"; return true; }
        if (t == "italic" || t == "oblique") { enumExpr = "global::WowUI.Style.CssFontStyle.Italic"; return true; }
        enumExpr = string.Empty;
        return false;
    }

    public static bool TryParseTextDecoration(string raw, out string lineEnumExpr, out string? colorExpr)
    {
        lineEnumExpr = "global::WowUI.Style.CssTextDecorationLine.None";
        colorExpr = null;
        var parts = SplitTopLevelWhitespace(raw);
        if (parts.Count == 0) return false;
        var lines = new List<string>(3);
        var sawNone = false;
        for (var i = 0; i < parts.Count; i++)
        {
            var tok = parts[i].ToLowerInvariant();
            if (tok == "none") { sawNone = true; continue; }
            if (tok == "underline") { lines.Add("global::WowUI.Style.CssTextDecorationLine.Underline"); continue; }
            if (tok == "overline") { lines.Add("global::WowUI.Style.CssTextDecorationLine.Overline"); continue; }
            if (tok == "line-through") { lines.Add("global::WowUI.Style.CssTextDecorationLine.LineThrough"); continue; }
            if (tok == "solid" || tok == "double" || tok == "dotted" || tok == "dashed" || tok == "wavy") continue;
            if (TryFormatColorExpr(parts[i], out var col)) { colorExpr = col; continue; }
            return false;
        }
        if (sawNone && lines.Count > 0) return false;
        if (!sawNone && lines.Count == 0 && colorExpr == null) return false;
        if (lines.Count > 0) lineEnumExpr = lines.Count == 1 ? lines[0] : "(" + string.Join(" | ", lines) + ")";
        return true;
    }

    public static bool TryMapTextTransform(string raw, out string enumExpr)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "none": enumExpr = "global::WowUI.Style.CssTextTransform.None"; return true;
            case "uppercase": enumExpr = "global::WowUI.Style.CssTextTransform.Uppercase"; return true;
            case "lowercase": enumExpr = "global::WowUI.Style.CssTextTransform.Lowercase"; return true;
            case "capitalize": enumExpr = "global::WowUI.Style.CssTextTransform.Capitalize"; return true;
            default: enumExpr = string.Empty; return false;
        }
    }

    public static bool TryMapWordBreak(string raw, out string enumExpr)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "normal": enumExpr = "global::WowUI.Style.CssWordBreak.Normal"; return true;
            case "break-all": enumExpr = "global::WowUI.Style.CssWordBreak.BreakAll"; return true;
            case "keep-all": enumExpr = "global::WowUI.Style.CssWordBreak.KeepAll"; return true;
            default: enumExpr = string.Empty; return false;
        }
    }

    public static bool TryMapOverflowWrap(string raw, out string enumExpr)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "normal": enumExpr = "global::WowUI.Style.CssOverflowWrap.Normal"; return true;
            case "break-word": enumExpr = "global::WowUI.Style.CssOverflowWrap.BreakWord"; return true;
            case "anywhere": enumExpr = "global::WowUI.Style.CssOverflowWrap.Anywhere"; return true;
            default: enumExpr = string.Empty; return false;
        }
    }

    public static bool TryParseTextShadow(string raw, out string expr)
    {
        expr = "global::WowUI.Style.TextShadowToken.None";
        var t = raw.Trim();
        if (t.Length == 0) return false;
        if (string.Equals(t, "none", StringComparison.OrdinalIgnoreCase)) return true;

        var parts = SplitTopLevelWhitespace(t);
        if (parts.Count < 2 || parts.Count > 4) return false;
        var nums = new List<float>(3);
        string? colorExpr = null;
        for (var i = 0; i < parts.Count; i++)
        {
            if (CssValueParser.TryParseLength(parts[i], out var len) && len.Kind == ParsedCssLengthKind.Px)
            {
                if (nums.Count >= 3) return false;
                nums.Add(len.Px);
            }
            else if (colorExpr == null && TryFormatColorExpr(parts[i], out var c))
            {
                colorExpr = c;
            }
            else return false;
        }
        if (nums.Count < 2) return false;
        var blur = nums.Count >= 3 ? Math.Max(0f, nums[2]) : 0f;
        colorExpr ??= "new ColorRgba(0, 0, 0, 128)";
        expr = $"new global::WowUI.Style.TextShadowToken({FormatFloat(nums[0])}, {FormatFloat(nums[1])}, {FormatFloat(blur)}, {colorExpr}, true)";
        return true;
    }

    public static bool TryMapVisibility(string raw, out string enumExpr)
    {
        var t = raw.Trim().ToLowerInvariant();
        if (t == "visible") { enumExpr = "global::WowUI.Style.CssVisibility.Visible"; return true; }
        if (t == "hidden" || t == "collapse") { enumExpr = "global::WowUI.Style.CssVisibility.Hidden"; return true; }
        enumExpr = string.Empty;
        return false;
    }

    public static bool TryMapPointerEvents(string raw, out string enumExpr)
    {
        var t = raw.Trim().ToLowerInvariant();
        if (t == "auto") { enumExpr = "global::WowUI.Style.CssPointerEvents.Auto"; return true; }
        if (t == "none") { enumExpr = "global::WowUI.Style.CssPointerEvents.None"; return true; }
        enumExpr = string.Empty;
        return false;
    }

    public static bool TryMapCursor(string raw, out string enumExpr)
    {
        var member = raw.Trim().ToLowerInvariant() switch
        {
            "auto" => "Auto",
            "default" => "Default",
            "pointer" => "Pointer",
            "text" => "Text",
            "move" => "Move",
            "not-allowed" => "NotAllowed",
            "grab" => "Grab",
            "grabbing" => "Grabbing",
            "crosshair" => "Crosshair",
            "help" => "Help",
            "wait" => "Wait",
            "progress" => "Progress",
            "ew-resize" => "EwResize",
            "ns-resize" => "NsResize",
            "nwse-resize" => "NwseResize",
            "nesw-resize" => "NeswResize",
            "col-resize" => "ColResize",
            "row-resize" => "RowResize",
            "zoom-in" => "ZoomIn",
            "zoom-out" => "ZoomOut",
            "none" => "None",
            _ => null
        };
        if (member != null)
        {
            enumExpr = "global::WowUI.Style.CssCursor." + member;
            return true;
        }
        enumExpr = string.Empty;
        return false;
    }

    public static bool TryValidateGridTemplateAreas(string raw)
    {
        var t = raw.Trim();
        if (t.Length == 0) return false;
        if (string.Equals(t, "none", StringComparison.OrdinalIgnoreCase)) return true;
        var i = 0;
        var colCount = -1;
        var rowCount = 0;
        while (i < t.Length)
        {
            while (i < t.Length && char.IsWhiteSpace(t[i])) i++;
            if (i >= t.Length) break;
            if (t[i] != '"' && t[i] != '\'') return false;
            var q = t[i++];
            var start = i;
            while (i < t.Length && t[i] != q) i++;
            if (i >= t.Length) return false;
            var rowCols = SplitTopLevelWhitespace(t.Substring(start, i - start)).Count;
            i++;
            if (rowCols == 0) return false;
            if (colCount < 0) colCount = rowCols;
            else if (rowCols != colCount) return false;
            rowCount++;
        }
        return rowCount > 0;
    }

    public static bool TryParseGridArea(
        string raw,
        out string? areaName,
        out string? rowStart,
        out string? colStart,
        out string? rowEnd,
        out string? colEnd)
    {
        areaName = null;
        rowStart = colStart = rowEnd = colEnd = null;
        var t = raw.Trim();
        if (t.Length == 0) return false;

        if (t.IndexOf('/') < 0)
        {
            if (TryParseGridLinePlacement(t, out var singleLine))
            {
                rowStart = singleLine;
                return true;
            }
            // Named grid area identifier (e.g. "header", "sidebar", "main-content")
            for (var i = 0; i < t.Length; i++)
            {
                var c = t[i];
                if (!char.IsLetterOrDigit(c) && c != '-' && c != '_') return false;
            }
            areaName = t;
            return true;
        }

        var parts = t.Split('/');
        if (parts.Length < 2 || parts.Length > 4) return false;
        if (!TryParseGridLinePlacement(parts[0], out var rs)) return false;
        if (!TryParseGridLinePlacement(parts[1], out var cs)) return false;
        rowStart = rs;
        colStart = cs;
        if (parts.Length >= 3)
        {
            if (!TryParseGridLinePlacement(parts[2], out var re)) return false;
            rowEnd = re;
        }
        if (parts.Length == 4)
        {
            if (!TryParseGridLinePlacement(parts[3], out var ce)) return false;
            colEnd = ce;
        }
        return true;
    }

    public static bool TryParsePlaceItems(string raw, out string alignExpr, out string justifyExpr)
    {
        alignExpr = justifyExpr = string.Empty;
        var parts = SplitTopLevelWhitespace(raw);
        if (parts.Count == 1 && TryMapAlignItems(parts[0], out var a)) { alignExpr = justifyExpr = a; return true; }
        if (parts.Count == 2 && TryMapAlignItems(parts[0], out alignExpr) && TryMapAlignItems(parts[1], out justifyExpr)) return true;
        return false;
    }

    public static bool TryParsePlaceSelf(string raw, out string alignExpr, out string justifyExpr)
    {
        alignExpr = justifyExpr = string.Empty;
        var parts = SplitTopLevelWhitespace(raw);
        if (parts.Count == 1 && TryMapAlignSelf(parts[0], out var a)) { alignExpr = justifyExpr = a; return true; }
        if (parts.Count == 2 && TryMapAlignSelf(parts[0], out alignExpr) && TryMapAlignSelf(parts[1], out justifyExpr)) return true;
        return false;
    }

    public static bool TryParsePlaceContent(string raw, out string alignExpr, out string justifyExpr)
    {
        alignExpr = justifyExpr = string.Empty;
        var parts = SplitTopLevelWhitespace(raw);
        if (parts.Count == 1 && TryMapAlignContent(parts[0], out alignExpr) && TryMapJustifyContent(parts[0], out justifyExpr)) return true;
        if (parts.Count == 1 && TryMapAlignContent(parts[0], out alignExpr)) { justifyExpr = "global::WowUI.Layout.JustifyContent.Start"; return true; }
        if (parts.Count == 2 && TryMapAlignContent(parts[0], out alignExpr) && TryMapJustifyContent(parts[1], out justifyExpr)) return true;
        return false;
    }

    // =========================================================================
    // LayoutLength, Inset & Margin Auto Parsers
    // =========================================================================

    public static bool TryParseLayoutLength(string raw, bool allowNoneAsAuto, out string expr)
    {
        expr = string.Empty;
        var t = raw.Trim();
        if (t.Length == 0) return false;

        if (IsSingleBraceExpression(t))
        {
            expr = $"global::WowUI.Layout.LayoutLength.Px((float)({UnwrapBraces(t)}))";
            return true;
        }

        if (string.Equals(t, "auto", StringComparison.OrdinalIgnoreCase) ||
            (allowNoneAsAuto && string.Equals(t, "none", StringComparison.OrdinalIgnoreCase)))
        {
            expr = "global::WowUI.Layout.LayoutLength.Auto";
            return true;
        }

        if (CssValueParser.TryParseLength(t, out var len))
        {
            if (len.Kind == ParsedCssLengthKind.Px)
            {
                expr = $"global::WowUI.Layout.LayoutLength.Px({FormatFloat(len.Px)})";
                return true;
            }
            if (len.Kind == ParsedCssLengthKind.Percent)
            {
                expr = $"global::WowUI.Layout.LayoutLength.Percent({FormatFloat(len.Percent)})";
                return true;
            }
            if (len.Kind == ParsedCssLengthKind.Auto)
            {
                expr = "global::WowUI.Layout.LayoutLength.Auto";
                return true;
            }
            // Full CSS unit & math parity: em, rem, vw, vh, vmin, vmax, calc(), min(), max(), clamp()
            var escaped = t.Replace("\\", "\\\\").Replace("\"", "\\\"");
            expr = $"global::WowUI.Layout.LayoutLength.FromCss(CssLength.Parse(\"{escaped}\"))";
            return true;
        }

        return false;
    }

    public static bool TryParseInsetShorthand(string raw, out List<string> exprs)
    {
        exprs = new List<string>(4);
        var parts = SplitTopLevelWhitespace(raw);
        if (parts.Count < 1 || parts.Count > 4) return false;

        for (var i = 0; i < parts.Count; i++)
        {
            if (!TryParseLayoutLength(parts[i], allowNoneAsAuto: false, out var e))
            {
                exprs.Clear();
                return false;
            }
            exprs.Add(e);
        }

        return true;
    }

    /// <summary>
    /// Parses CSS <c>margin</c> declarations containing at least one <c>auto</c> keyword, returning both
    /// the <c>RuleBuilder.Margin(...)</c> argument expression (with <c>0</c> for auto edges) and the
    /// <c>AutoMarginEdges</c> bitmask expression for <c>LayoutStyleTable</c>.
    /// </summary>
    public static bool TryParseMarginAuto(string raw, out string ruleBuilderArgsExpr, out string autoEdgesExpr)
    {
        ruleBuilderArgsExpr = string.Empty;
        autoEdgesExpr = string.Empty;

        var parts = SplitTopLevelWhitespace(raw);
        if (parts.Count < 1 || parts.Count > 4) return false;

        var hasAuto = false;
        for (var i = 0; i < parts.Count; i++)
        {
            if (string.Equals(parts[i], "auto", StringComparison.OrdinalIgnoreCase))
            {
                hasAuto = true;
                break;
            }
        }
        if (!hasAuto) return false;

        // Expand CSS 1/2/3/4-value box shorthand into (top, right, bottom, left)
        string topRaw, rightRaw, bottomRaw, leftRaw;
        if (parts.Count == 1)
        {
            topRaw = rightRaw = bottomRaw = leftRaw = parts[0];
        }
        else if (parts.Count == 2)
        {
            topRaw = bottomRaw = parts[0];
            rightRaw = leftRaw = parts[1];
        }
        else if (parts.Count == 3)
        {
            topRaw = parts[0];
            rightRaw = leftRaw = parts[1];
            bottomRaw = parts[2];
        }
        else
        {
            topRaw = parts[0];
            rightRaw = parts[1];
            bottomRaw = parts[2];
            leftRaw = parts[3];
        }

        var topAuto = string.Equals(topRaw, "auto", StringComparison.OrdinalIgnoreCase);
        var rightAuto = string.Equals(rightRaw, "auto", StringComparison.OrdinalIgnoreCase);
        var bottomAuto = string.Equals(bottomRaw, "auto", StringComparison.OrdinalIgnoreCase);
        var leftAuto = string.Equals(leftRaw, "auto", StringComparison.OrdinalIgnoreCase);

        if ((!topAuto && !IsValidSingleLengthToken(topRaw, allowAuto: false, allowBorderWidthKeywords: false)) ||
            (!rightAuto && !IsValidSingleLengthToken(rightRaw, allowAuto: false, allowBorderWidthKeywords: false)) ||
            (!bottomAuto && !IsValidSingleLengthToken(bottomRaw, allowAuto: false, allowBorderWidthKeywords: false)) ||
            (!leftAuto && !IsValidSingleLengthToken(leftRaw, allowAuto: false, allowBorderWidthKeywords: false)))
        {
            return false;
        }

        if (topAuto && rightAuto && bottomAuto && leftAuto)
        {
            autoEdgesExpr = "global::WowUI.Layout.AutoMarginEdges.All";
            ruleBuilderArgsExpr = "0f";
            return true;
        }

        if (!topAuto && !bottomAuto && leftAuto && rightAuto)
        {
            autoEdgesExpr = "global::WowUI.Layout.AutoMarginEdges.Horizontal";
        }
        else if (topAuto && bottomAuto && !leftAuto && !rightAuto)
        {
            autoEdgesExpr = "global::WowUI.Layout.AutoMarginEdges.Vertical";
        }
        else
        {
            var flags = new List<string>(4);
            if (topAuto) flags.Add("global::WowUI.Layout.AutoMarginEdges.Top");
            if (rightAuto) flags.Add("global::WowUI.Layout.AutoMarginEdges.Right");
            if (bottomAuto) flags.Add("global::WowUI.Layout.AutoMarginEdges.Bottom");
            if (leftAuto) flags.Add("global::WowUI.Layout.AutoMarginEdges.Left");
            autoEdgesExpr = string.Join(" | ", flags);
        }

        var topCss = topAuto ? "CssLength.Zero" : FormatCssLengthArg(topRaw);
        var rightCss = rightAuto ? "CssLength.Zero" : FormatCssLengthArg(rightRaw);
        var bottomCss = bottomAuto ? "CssLength.Zero" : FormatCssLengthArg(bottomRaw);
        var leftCss = leftAuto ? "CssLength.Zero" : FormatCssLengthArg(leftRaw);

        ruleBuilderArgsExpr = $"new CssEdgeInsets({topCss}, {rightCss}, {bottomCss}, {leftCss})";
        return true;
    }

    // =========================================================================
    // Border Shorthand Parser
    // =========================================================================

    /// <summary>
    /// Parses CSS <c>border</c> shorthand (e.g. <c>1px solid #d9d9d9</c>, <c>2px dashed red</c>,
    /// <c>{token.LineWidth} solid {token.ColorBorder}</c>, <c>none</c>).
    /// </summary>
    public static bool TryParseBorderShorthand(string raw, out string? widthExpr, out string? colorExpr)
        => TryParseBorderShorthand(raw, out widthExpr, out colorExpr, out _, out _);

    /// <summary>
    /// Parses CSS <c>border</c> shorthand, preserving width, color (or <c>currentColor</c>), and <c>CssBorderStyle</c>.
    /// </summary>
    public static bool TryParseBorderShorthand(
        string raw,
        out string? widthExpr,
        out string? colorExpr,
        out string? styleExpr,
        out bool colorIsCurrentColor)
    {
        widthExpr = null;
        colorExpr = null;
        styleExpr = null;
        colorIsCurrentColor = false;

        var t = raw.Trim();
        if (t.Length == 0) return false;

        if (string.Equals(t, "none", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(t, "hidden", StringComparison.OrdinalIgnoreCase))
        {
            widthExpr = "0f";
            styleExpr = "global::WowUI.Style.CssBorderStyle.None";
            return true;
        }
        if (string.Equals(t, "0", StringComparison.Ordinal))
        {
            widthExpr = "0f";
            return true;
        }

        var parts = SplitTopLevelWhitespace(t);
        if (parts.Count == 0 || parts.Count > 3) return false;

        var seenStyle = false;
        var seenNoneOrHidden = false;
        var dynamicTokens = new List<(string Expr, bool AfterStyle)>(2);

        for (var i = 0; i < parts.Count; i++)
        {
            var tok = parts[i];
            if (BorderStyleKeywords.Contains(tok))
            {
                if (seenStyle) return false;
                seenStyle = true;
                if (TryMapBorderStyle(tok, out var mappedStyle))
                {
                    styleExpr = mappedStyle;
                }
                if (string.Equals(tok, "none", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tok, "hidden", StringComparison.OrdinalIgnoreCase))
                {
                    seenNoneOrHidden = true;
                }
                continue;
            }

            if (string.Equals(tok, "thin", StringComparison.OrdinalIgnoreCase))
            {
                if (widthExpr != null) return false;
                widthExpr = "1f";
                continue;
            }
            if (string.Equals(tok, "medium", StringComparison.OrdinalIgnoreCase))
            {
                if (widthExpr != null) return false;
                widthExpr = "2f";
                continue;
            }
            if (string.Equals(tok, "thick", StringComparison.OrdinalIgnoreCase))
            {
                if (widthExpr != null) return false;
                widthExpr = "4f";
                continue;
            }

            if (IsSingleBraceExpression(tok))
            {
                dynamicTokens.Add((UnwrapBraces(tok), seenStyle));
                continue;
            }

            if (CssValueParser.TryParseLength(tok, out var parsedLen) && parsedLen.Kind != ParsedCssLengthKind.Auto)
            {
                if (widthExpr != null) return false;
                widthExpr = parsedLen.Kind == ParsedCssLengthKind.Px
                    ? FormatFloat(parsedLen.Px)
                    : FormatCssLengthCtor(parsedLen);
                continue;
            }

            if (CssValueParser.IsCurrentColor(tok))
            {
                if (colorExpr != null || colorIsCurrentColor) return false;
                colorIsCurrentColor = true;
                continue;
            }

            if (TryFormatColorExpr(tok, out var parsedColor))
            {
                if (colorExpr != null || colorIsCurrentColor) return false;
                colorExpr = parsedColor;
                continue;
            }

            return false;
        }

        // Resolve dynamic {token.*} slots in border shorthand
        for (var i = 0; i < dynamicTokens.Count; i++)
        {
            var dyn = dynamicTokens[i];
            if (widthExpr == null && colorExpr == null && !colorIsCurrentColor)
            {
                // When followed by another dynamic token, first is width and second is color.
                if (i + 1 < dynamicTokens.Count)
                {
                    widthExpr = dyn.Expr;
                }
                else if (dyn.AfterStyle || LooksLikeColorExpression(dyn.Expr))
                {
                    colorExpr = dyn.Expr;
                }
                else
                {
                    widthExpr = dyn.Expr;
                }
            }
            else if (widthExpr == null)
            {
                widthExpr = dyn.Expr;
            }
            else if (colorExpr == null && !colorIsCurrentColor)
            {
                colorExpr = dyn.Expr;
            }
            else
            {
                return false;
            }
        }

        if (seenNoneOrHidden && widthExpr == null)
        {
            widthExpr = "0f";
        }

        return widthExpr != null || colorExpr != null || colorIsCurrentColor || styleExpr != null;
    }

    /// <summary>
    /// Token-level border shorthand parser shared by HotReload, PreviewHost, and DevTools so border parsing
    /// follows the exact same token rules as <see cref="TryParseBorderShorthand"/>.
    /// </summary>
    public static bool TryParseBorderShorthandTokens(
        string raw,
        out string? widthToken,
        out string? colorToken,
        out string? styleMemberName,
        out bool isNoneOrHidden)
    {
        widthToken = null;
        colorToken = null;
        styleMemberName = null;
        isNoneOrHidden = false;

        var t = raw.Trim();
        if (t.Length == 0) return false;

        if (string.Equals(t, "none", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(t, "hidden", StringComparison.OrdinalIgnoreCase))
        {
            widthToken = "0px";
            styleMemberName = "None";
            isNoneOrHidden = true;
            return true;
        }
        if (string.Equals(t, "0", StringComparison.Ordinal))
        {
            widthToken = "0px";
            return true;
        }

        var parts = SplitTopLevelWhitespace(t);
        if (parts.Count == 0 || parts.Count > 3) return false;

        var seenStyle = false;
        var dynamicTokens = new List<(string Raw, bool AfterStyle)>(2);

        for (var i = 0; i < parts.Count; i++)
        {
            var tok = parts[i];
            if (BorderStyleKeywords.Contains(tok))
            {
                if (seenStyle) return false;
                seenStyle = true;
                TryMapBorderStyleName(tok, out styleMemberName);
                if (string.Equals(tok, "none", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tok, "hidden", StringComparison.OrdinalIgnoreCase))
                {
                    isNoneOrHidden = true;
                }
                continue;
            }

            if (string.Equals(tok, "thin", StringComparison.OrdinalIgnoreCase))
            {
                if (widthToken != null) return false;
                widthToken = "1px";
                continue;
            }
            if (string.Equals(tok, "medium", StringComparison.OrdinalIgnoreCase))
            {
                if (widthToken != null) return false;
                widthToken = "2px";
                continue;
            }
            if (string.Equals(tok, "thick", StringComparison.OrdinalIgnoreCase))
            {
                if (widthToken != null) return false;
                widthToken = "4px";
                continue;
            }

            if (IsSingleBraceExpression(tok))
            {
                dynamicTokens.Add((tok, seenStyle));
                continue;
            }

            if (CssValueParser.TryParseLength(tok, out var len) && len.Kind != ParsedCssLengthKind.Auto)
            {
                if (widthToken != null) return false;
                widthToken = tok;
                continue;
            }

            if (CssValueParser.IsCurrentColor(tok) || CssValueParser.TryParseColor(tok, out _, out _, out _, out _))
            {
                if (colorToken != null) return false;
                colorToken = tok;
                continue;
            }

            return false;
        }

        for (var i = 0; i < dynamicTokens.Count; i++)
        {
            var dyn = dynamicTokens[i];
            if (widthToken == null && colorToken == null)
            {
                if (i + 1 < dynamicTokens.Count) widthToken = dyn.Raw;
                else if (dyn.AfterStyle || LooksLikeColorExpression(UnwrapBraces(dyn.Raw))) colorToken = dyn.Raw;
                else widthToken = dyn.Raw;
            }
            else if (widthToken == null) widthToken = dyn.Raw;
            else if (colorToken == null) colorToken = dyn.Raw;
            else return false;
        }

        if (isNoneOrHidden && widthToken == null)
        {
            widthToken = "0px";
        }

        return widthToken != null || colorToken != null || styleMemberName != null;
    }

    private static bool LooksLikeColorExpression(string expr)
        => expr.Contains("Color", StringComparison.OrdinalIgnoreCase)
        || expr.Contains("Bg", StringComparison.OrdinalIgnoreCase)
        || expr.Contains("Rgba", StringComparison.OrdinalIgnoreCase)
        || expr.Contains("FastColor", StringComparison.OrdinalIgnoreCase)
        || expr.Contains("Border", StringComparison.OrdinalIgnoreCase);

    // =========================================================================
    // Box-Shadow Parser (1..3 layers -> BoxShadowLayer / BoxShadowToken)
    // =========================================================================

    public static bool TryParseBoxShadow(string raw, out string emittedExpr, out bool isSingleBraceExpr)
    {
        emittedExpr = string.Empty;
        isSingleBraceExpr = false;

        var t = raw.Trim();
        if (t.Length == 0) return false;

        if (string.Equals(t, "none", StringComparison.OrdinalIgnoreCase))
        {
            emittedExpr = "BoxShadowToken.None";
            return true;
        }

        if (IsSingleBraceExpression(t))
        {
            emittedExpr = UnwrapBraces(t);
            isSingleBraceExpr = true;
            return true;
        }

        var layerSpecs = SplitTopLevelCommas(t);
        if (layerSpecs.Count < 1 || layerSpecs.Count > 3) return false;

        var layerExprs = new List<string>(layerSpecs.Count);
        for (var i = 0; i < layerSpecs.Count; i++)
        {
            if (!TryParseBoxShadowLayer(layerSpecs[i], out var layerExpr))
            {
                return false;
            }
            layerExprs.Add(layerExpr);
        }

        if (layerExprs.Count == 1)
        {
            emittedExpr = layerExprs[0];
            return true;
        }

        if (layerExprs.Count == 2)
        {
            emittedExpr = $"new BoxShadowToken({layerExprs[0]}, {layerExprs[1]}, LayerCount: 2)";
            return true;
        }

        emittedExpr = $"new BoxShadowToken({layerExprs[0]}, {layerExprs[1]}, {layerExprs[2]}, LayerCount: 3)";
        return true;
    }

    private static bool TryParseBoxShadowLayer(string rawLayer, out string layerExpr)
    {
        layerExpr = string.Empty;
        var parts = SplitTopLevelWhitespace(rawLayer);
        if (parts.Count < 2) return false;

        var inset = false;
        string? colorExpr = null;
        var lengths = new List<string>(4);
        var lengthsStarted = false;
        var lengthsEnded = false;

        for (var i = 0; i < parts.Count; i++)
        {
            var tok = parts[i];
            if (string.Equals(tok, "inset", StringComparison.OrdinalIgnoreCase))
            {
                if (inset) return false;
                inset = true;
                if (lengthsStarted) lengthsEnded = true;
                continue;
            }

            if (TryParsePxLengthForShadow(tok, out var pxVal, out var isNegativeLiteral))
            {
                if (lengthsEnded || lengths.Count >= 4) return false;
                // CSS spec: 3rd length (blur-radius) cannot be negative
                if (lengths.Count == 2 && isNegativeLiteral) return false;
                lengthsStarted = true;
                lengths.Add(pxVal);
                continue;
            }

            if (TryFormatColorExpr(tok, out var parsedColor))
            {
                if (colorExpr != null) return false;
                colorExpr = parsedColor;
                if (lengthsStarted) lengthsEnded = true;
                continue;
            }

            if (IsSingleBraceExpression(tok))
            {
                var unwrapped = UnwrapBraces(tok);
                // If we already have >= 2 lengths and either look like color or are at the end, treat as color
                if (colorExpr == null && (lengths.Count >= 2 && (LooksLikeColorExpression(unwrapped) || i == parts.Count - 1)))
                {
                    colorExpr = unwrapped;
                    if (lengthsStarted) lengthsEnded = true;
                    continue;
                }
                if (!lengthsEnded && lengths.Count < 4)
                {
                    lengthsStarted = true;
                    lengths.Add(unwrapped);
                    continue;
                }
                if (colorExpr == null)
                {
                    colorExpr = unwrapped;
                    continue;
                }
                return false;
            }

            return false;
        }

        if (lengths.Count < 2) return false;

        var ox = lengths[0];
        var oy = lengths[1];
        var blur = lengths.Count >= 3 ? lengths[2] : "0f";
        var spread = lengths.Count >= 4 ? lengths[3] : "0f";
        var color = colorExpr ?? "new ColorRgba(0, 0, 0, 255)";

        layerExpr = inset
            ? $"new BoxShadowLayer({ox}, {oy}, {blur}, {spread}, {color}, Inset: true)"
            : $"new BoxShadowLayer({ox}, {oy}, {blur}, {spread}, {color})";
        return true;
    }

    private static bool TryParsePxLengthForShadow(string tok, out string expr, out bool isNegative)
    {
        expr = string.Empty;
        isNegative = false;
        if (CssValueParser.TryParseLength(tok, out var len) && len.Kind == ParsedCssLengthKind.Px)
        {
            isNegative = len.Px < 0f;
            expr = FormatFloat(len.Px);
            return true;
        }
        return false;
    }

    // =========================================================================
    // CSS Grid Track List & Line Placement Compile-Time Parsers
    // =========================================================================

    public static bool TryParseGridTemplateTracks(string raw, out string emittedExpr, out bool isDynamic)
    {
        emittedExpr = string.Empty;
        isDynamic = false;

        var t = raw.Trim();
        if (t.Length == 0) return false;

        if (IsSingleBraceExpression(t))
        {
            emittedExpr = $"global::WowUI.Layout.GridTemplateTracks.Parse({UnwrapBraces(t)})";
            isDynamic = true;
            return true;
        }

        if (string.Equals(t, "none", StringComparison.OrdinalIgnoreCase))
        {
            emittedExpr = "global::WowUI.Layout.GridTemplateTracks.Empty";
            return true;
        }

        var trackExprs = new List<string>(8);
        var pos = 0;
        while (pos < t.Length)
        {
            while (pos < t.Length && char.IsWhiteSpace(t[pos])) pos++;
            if (pos >= t.Length) break;

            if (!ReadTopLevelGridToken(t, ref pos, out var token))
            {
                return false;
            }

            if (StartsWithFunction(token, "repeat"))
            {
                if (TryParseGridAutoRepeat(token))
                {
                    // Auto-repeat track lists defer expansion until container size is known; emit GridTemplateTracks.Parse(...)
                    emittedExpr = $"global::WowUI.Layout.GridTemplateTracks.Parse(\"{EscapeCSharpString(t)}\")";
                    return true;
                }
                if (!TryParseGridRepeat(token, trackExprs))
                {
                    return false;
                }
            }
            else
            {
                if (!TryParseGridTrackSize(token, out var single))
                {
                    return false;
                }
                trackExprs.Add(single);
                if (trackExprs.Count > MaxGridRepeatExpansion) return false;
            }
        }

        if (trackExprs.Count == 0) return false;

        var sb = new StringBuilder();
        sb.Append("global::WowUI.Layout.GridTemplateTracks.From(");
        for (var i = 0; i < trackExprs.Count; i++)
        {
            if (i > 0) sb.Append(", ");
            sb.Append(trackExprs[i]);
        }
        sb.Append(')');
        emittedExpr = sb.ToString();
        return true;
    }

    private static bool TryParseGridAutoRepeat(string token)
    {
        var openIdx = token.IndexOf('(');
        if (openIdx < 0 || token[token.Length - 1] != ')') return false;
        var inner = token.Substring(openIdx + 1, token.Length - openIdx - 2).Trim();
        var commaIdx = FindTopLevelChar(inner, ',');
        if (commaIdx <= 0 || commaIdx >= inner.Length - 1) return false;
        var countStr = inner.Substring(0, commaIdx).Trim();
        if (!string.Equals(countStr, "auto-fill", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(countStr, "auto-fit", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        var patternStr = inner.Substring(commaIdx + 1).Trim();
        if (patternStr.Length == 0) return false;
        var pos = 0;
        var count = 0;
        while (pos < patternStr.Length)
        {
            while (pos < patternStr.Length && char.IsWhiteSpace(patternStr[pos])) pos++;
            if (pos >= patternStr.Length) break;
            if (!ReadTopLevelGridToken(patternStr, ref pos, out var subTok)) return false;
            if (StartsWithFunction(subTok, "repeat") || !TryParseGridTrackSize(subTok, out _)) return false;
            count++;
        }
        return count > 0;
    }

    private static bool TryParseGridRepeat(string token, List<string> target)
    {
        var openIdx = token.IndexOf('(');
        if (openIdx < 0 || token[token.Length - 1] != ')') return false;
        var inner = token.Substring(openIdx + 1, token.Length - openIdx - 2).Trim();

        var commaIdx = FindTopLevelChar(inner, ',');
        if (commaIdx <= 0 || commaIdx >= inner.Length - 1) return false;

        var countStr = inner.Substring(0, commaIdx).Trim();
        if (!int.TryParse(countStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var repeatCount)
            || repeatCount < 1
            || repeatCount > MaxGridRepeatExpansion)
        {
            return false;
        }

        var patternStr = inner.Substring(commaIdx + 1).Trim();
        if (patternStr.Length == 0) return false;

        var pattern = new List<string>(4);
        var pos = 0;
        while (pos < patternStr.Length)
        {
            while (pos < patternStr.Length && char.IsWhiteSpace(patternStr[pos])) pos++;
            if (pos >= patternStr.Length) break;

            if (!ReadTopLevelGridToken(patternStr, ref pos, out var subTok)) return false;
            if (StartsWithFunction(subTok, "repeat") || !TryParseGridTrackSize(subTok, out var subExpr))
            {
                return false;
            }
            pattern.Add(subExpr);
        }

        if (pattern.Count == 0 || (long)target.Count + (long)repeatCount * pattern.Count > MaxGridRepeatExpansion)
        {
            return false;
        }

        for (var r = 0; r < repeatCount; r++)
        {
            for (var p = 0; p < pattern.Count; p++)
            {
                target.Add(pattern[p]);
            }
        }

        return true;
    }

    public static bool TryParseGridTrackSize(string token, out string emittedExpr)
    {
        emittedExpr = string.Empty;
        var s = token.Trim();
        if (s.Length == 0) return false;

        if (StartsWithFunction(s, "minmax"))
        {
            var openIdx = s.IndexOf('(');
            if (openIdx < 0 || s[s.Length - 1] != ')') return false;
            var inner = s.Substring(openIdx + 1, s.Length - openIdx - 2).Trim();
            var commaIdx = FindTopLevelChar(inner, ',');
            if (commaIdx <= 0 || commaIdx >= inner.Length - 1) return false;

            var minStr = inner.Substring(0, commaIdx).Trim();
            var maxStr = inner.Substring(commaIdx + 1).Trim();
            if (!TryParseGridBreadth(minStr, allowFr: false, out var minExpr) ||
                !TryParseGridBreadth(maxStr, allowFr: true, out var maxExpr))
            {
                return false;
            }

            emittedExpr = $"global::WowUI.Layout.GridTrackSize.MinMax({minExpr}, {maxExpr})";
            return true;
        }

        if (string.Equals(s, "auto", StringComparison.OrdinalIgnoreCase))
        {
            emittedExpr = "global::WowUI.Layout.GridTrackSize.Auto";
            return true;
        }

        if (TryParseNonNegativeUnit(s, "px", out var px))
        {
            emittedExpr = $"global::WowUI.Layout.GridTrackSize.Px({FormatFloat(px)})";
            return true;
        }

        if (TryParseNonNegativeUnit(s, "fr", out var fr))
        {
            emittedExpr = $"global::WowUI.Layout.GridTrackSize.Fr({FormatFloat(fr)})";
            return true;
        }

        if (TryParseNonNegativeUnit(s, "%", out var pct))
        {
            emittedExpr = $"global::WowUI.Layout.GridTrackSize.Percent({FormatFloat(pct)})";
            return true;
        }

        if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var zeroVal) && zeroVal == 0f)
        {
            emittedExpr = "global::WowUI.Layout.GridTrackSize.Px(0f)";
            return true;
        }

        return false;
    }

    private static bool TryParseGridBreadth(string s, bool allowFr, out string expr)
    {
        expr = string.Empty;
        if (s.Length == 0) return false;

        if (string.Equals(s, "auto", StringComparison.OrdinalIgnoreCase))
        {
            expr = "global::WowUI.Layout.GridTrackBreadth.Auto";
            return true;
        }

        if (TryParseNonNegativeUnit(s, "px", out var px))
        {
            expr = $"global::WowUI.Layout.GridTrackBreadth.Px({FormatFloat(px)})";
            return true;
        }

        if (allowFr && TryParseNonNegativeUnit(s, "fr", out var fr))
        {
            expr = $"global::WowUI.Layout.GridTrackBreadth.Fr({FormatFloat(fr)})";
            return true;
        }

        if (TryParseNonNegativeUnit(s, "%", out var pct))
        {
            expr = $"global::WowUI.Layout.GridTrackBreadth.Percent({FormatFloat(pct)})";
            return true;
        }

        if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var zeroVal) && zeroVal == 0f)
        {
            expr = "global::WowUI.Layout.GridTrackBreadth.Px(0f)";
            return true;
        }

        return false;
    }

    public static bool TryParseGridAxisShorthand(string raw, out string startExpr, out string endExpr)
    {
        startExpr = "global::WowUI.Layout.GridLinePlacement.Auto";
        endExpr = "global::WowUI.Layout.GridLinePlacement.Auto";

        var t = raw.Trim();
        if (t.Length == 0) return false;

        var slashIdx = t.IndexOf('/');
        if (slashIdx < 0)
        {
            return TryParseGridLinePlacement(t, out startExpr);
        }

        if (t.IndexOf('/', slashIdx + 1) >= 0) return false;

        return TryParseGridLinePlacement(t.Substring(0, slashIdx), out startExpr)
            && TryParseGridLinePlacement(t.Substring(slashIdx + 1), out endExpr);
    }

    public static bool TryParseGridLinePlacement(string raw, out string expr)
    {
        expr = "global::WowUI.Layout.GridLinePlacement.Auto";
        var s = raw.Trim();
        if (s.Length == 0) return false;

        if (string.Equals(s, "auto", StringComparison.OrdinalIgnoreCase))
        {
            expr = "global::WowUI.Layout.GridLinePlacement.Auto";
            return true;
        }

        if (s.Length > 4 &&
            s.StartsWith("span", StringComparison.OrdinalIgnoreCase) &&
            char.IsWhiteSpace(s[4]))
        {
            var countStr = s.Substring(4).Trim();
            if (int.TryParse(countStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) && count >= 1)
            {
                expr = $"global::WowUI.Layout.GridLinePlacement.Span({count.ToString(CultureInfo.InvariantCulture)})";
                return true;
            }
            return false;
        }

        if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var line) && line != 0)
        {
            expr = $"global::WowUI.Layout.GridLinePlacement.Line({line.ToString(CultureInfo.InvariantCulture)})";
            return true;
        }

        return false;
    }

    // =========================================================================
    // Transform, Transition & Animation Parsers (CSS-02)
    // =========================================================================

    public readonly struct ParsedTransform2D
    {
        public readonly float TranslateX;
        public readonly float TranslateY;
        public readonly float ScaleX;
        public readonly float ScaleY;
        public readonly float RotationDeg;
        public readonly float SkewXDeg;
        public readonly float SkewYDeg;
        public readonly float M11;
        public readonly float M12;
        public readonly float M21;
        public readonly float M22;
        public readonly bool HasCustomMatrix;
        public readonly bool IsNone;

        public ParsedTransform2D(
            float tx, float ty, float sx, float sy, float rot, float skx, float sky,
            bool isNone = false,
            float m11 = 1f, float m12 = 0f, float m21 = 0f, float m22 = 1f, bool hasCustomMatrix = false)
        {
            TranslateX = tx;
            TranslateY = ty;
            ScaleX = sx;
            ScaleY = sy;
            RotationDeg = rot;
            SkewXDeg = skx;
            SkewYDeg = sky;
            M11 = m11;
            M12 = m12;
            M21 = m21;
            M22 = m22;
            HasCustomMatrix = hasCustomMatrix;
            IsNone = isNone;
        }
    }

    public static bool TryParseTransform(string raw, out ParsedTransform2D result)
    {
        result = new ParsedTransform2D(0f, 0f, 1f, 1f, 0f, 0f, 0f, isNone: true);
        var s = raw.Trim();
        if (s.Length == 0) return false;
        if (string.Equals(s, "none", StringComparison.OrdinalIgnoreCase)) return true;

        // Row-vector 2D affine matrix: (m11, m12, m21, m22, m31, m32).
        // Compose left-to-right by pre-multiplying: accum = fn * accum.
        double am11 = 1.0, am12 = 0.0, am21 = 0.0, am22 = 1.0, am31 = 0.0, am32 = 0.0;
        var any = false;
        var pos = 0;

        while (pos < s.Length)
        {
            while (pos < s.Length && char.IsWhiteSpace(s[pos])) pos++;
            if (pos >= s.Length) break;

            var nameStart = pos;
            while (pos < s.Length && s[pos] != '(' && !char.IsWhiteSpace(s[pos])) pos++;
            var fn = s.Substring(nameStart, pos - nameStart).ToLowerInvariant();
            while (pos < s.Length && char.IsWhiteSpace(s[pos])) pos++;
            if (pos >= s.Length || s[pos] != '(') return false;
            pos++;
            var argStart = pos;
            var depth = 1;
            while (pos < s.Length && depth > 0)
            {
                if (s[pos] == '(') depth++;
                else if (s[pos] == ')') depth--;
                if (depth > 0) pos++;
            }
            if (depth != 0) return false;
            var argsRaw = s.Substring(argStart, pos - argStart).Trim();
            pos++;

            var args = SplitTopLevelCommas(argsRaw);
            if (args.Count == 0) return false;

            double fm11 = 1.0, fm12 = 0.0, fm21 = 0.0, fm22 = 1.0, fm31 = 0.0, fm32 = 0.0;
            switch (fn)
            {
                case "translatex":
                    if (args.Count != 1 || !TryParseTransformPx(args[0], out var vx)) return false;
                    fm31 = vx;
                    break;
                case "translatey":
                    if (args.Count != 1 || !TryParseTransformPx(args[0], out var vy)) return false;
                    fm32 = vy;
                    break;
                case "translate":
                case "translate3d":
                    if (args.Count < 1 || args.Count > 3 || !TryParseTransformPx(args[0], out var tvx)) return false;
                    fm31 = tvx;
                    if (args.Count >= 2)
                    {
                        if (!TryParseTransformPx(args[1], out var tvy)) return false;
                        fm32 = tvy;
                    }
                    if (args.Count == 3 && !TryParseTransformPx(args[2], out _)) return false;
                    break;
                case "scalex":
                    if (args.Count != 1 || !TryParseTransformScale(args[0], out var svx)) return false;
                    fm11 = svx;
                    break;
                case "scaley":
                    if (args.Count != 1 || !TryParseTransformScale(args[0], out var svy)) return false;
                    fm22 = svy;
                    break;
                case "scale":
                    if (args.Count == 1)
                    {
                        if (!TryParseTransformScale(args[0], out var sv)) return false;
                        fm11 = sv; fm22 = sv;
                    }
                    else if (args.Count == 2)
                    {
                        if (!TryParseTransformScale(args[0], out var sv1) || !TryParseTransformScale(args[1], out var sv2)) return false;
                        fm11 = sv1; fm22 = sv2;
                    }
                    else return false;
                    break;
                case "rotate":
                case "rotatez":
                    if (args.Count != 1 || !TryParseAngleDeg(args[0], out var deg)) return false;
                    var rad = deg * (Math.PI / 180.0);
                    var cos = Math.Cos(rad);
                    var sin = Math.Sin(rad);
                    fm11 = cos; fm12 = sin; fm21 = -sin; fm22 = cos;
                    break;
                case "skewx":
                    if (args.Count != 1 || !TryParseAngleDeg(args[0], out var kx)) return false;
                    fm21 = Math.Tan(kx * (Math.PI / 180.0));
                    break;
                case "skewy":
                    if (args.Count != 1 || !TryParseAngleDeg(args[0], out var ky)) return false;
                    fm12 = Math.Tan(ky * (Math.PI / 180.0));
                    break;
                case "skew":
                    if (args.Count == 1)
                    {
                        if (!TryParseAngleDeg(args[0], out var kx1)) return false;
                        fm21 = Math.Tan(kx1 * (Math.PI / 180.0));
                    }
                    else if (args.Count == 2)
                    {
                        if (!TryParseAngleDeg(args[0], out var kx2) || !TryParseAngleDeg(args[1], out var ky2)) return false;
                        fm21 = Math.Tan(kx2 * (Math.PI / 180.0));
                        fm12 = Math.Tan(ky2 * (Math.PI / 180.0));
                    }
                    else return false;
                    break;
                case "matrix":
                    if (args.Count != 6) return false;
                    var m = new float[6];
                    for (var i = 0; i < 6; i++)
                    {
                        if (!CssValueParser.TryParseNumber(args[i], out m[i])) return false;
                    }
                    fm11 = m[0]; fm12 = m[1]; fm21 = m[2]; fm22 = m[3]; fm31 = m[4]; fm32 = m[5];
                    break;
                default:
                    return false;
            }

            // Pre-multiply row-vector affine matrix: next = fn * accum
            var nm11 = fm11 * am11 + fm12 * am21;
            var nm12 = fm11 * am12 + fm12 * am22;
            var nm21 = fm21 * am11 + fm22 * am21;
            var nm22 = fm21 * am12 + fm22 * am22;
            var nm31 = fm31 * am11 + fm32 * am21 + am31;
            var nm32 = fm31 * am12 + fm32 * am22 + am32;
            am11 = nm11; am12 = nm12; am21 = nm21; am22 = nm22; am31 = nm31; am32 = nm32;
            any = true;
        }

        if (!any) return false;

        var sxOut = Math.Sqrt(am11 * am11 + am12 * am12);
        var det = am11 * am22 - am12 * am21;
        var rotRad = sxOut > 1e-6 ? Math.Atan2(am12, am11) : 0.0;
        var rotDeg = rotRad * (180.0 / Math.PI);
        var syOut = sxOut > 1e-6 ? det / sxOut : Math.Sqrt(am21 * am21 + am22 * am22);
        var skxDeg = 0.0;
        if (sxOut > 1e-6 && Math.Abs(syOut) > 1e-6)
        {
            var dot = (am11 * am21 + am12 * am22) / (sxOut * syOut);
            skxDeg = Math.Atan(dot) * (180.0 / Math.PI);
        }

        // Check if Scale * SkewX * Rotate reconstructs exact 2x2 linear matrix
        var tanK = Math.Tan(skxDeg * (Math.PI / 180.0));
        var cR = Math.Cos(rotRad);
        var sR = Math.Sin(rotRad);
        // Scale(sx,sy) * SkewX(k) * Rot(r)
        var r11 = sxOut * cR;
        var r12 = sxOut * sR;
        var r21 = syOut * (tanK * cR - sR);
        var r22 = syOut * (tanK * sR + cR);
        var needsMatrix = Math.Abs(r11 - am11) > 1e-4
            || Math.Abs(r12 - am12) > 1e-4
            || Math.Abs(r21 - am21) > 1e-4
            || Math.Abs(r22 - am22) > 1e-4;

        static float Snap0(double v) => Math.Abs(v) < 1e-6 ? 0f : (float)v;

        result = new ParsedTransform2D(
            Snap0(am31), Snap0(am32),
            Snap0(sxOut), Snap0(syOut),
            Snap0(rotDeg), Snap0(skxDeg), 0f,
            isNone: false,
            m11: Snap0(am11), m12: Snap0(am12), m21: Snap0(am21), m22: Snap0(am22),
            hasCustomMatrix: needsMatrix);
        return true;
    }

    public static bool TryParseTransformOrigin(string raw, out float originXRatio, out float originYRatio)
    {
        originXRatio = 0.5f;
        originYRatio = 0.5f;
        var parts = SplitTopLevelWhitespace(raw);
        if (parts.Count < 1 || parts.Count > 3) return false;
        if (parts.Count == 3 && !TryParseTransformPx(parts[2], out _)) return false;

        if (parts.Count == 1)
        {
            var t = parts[0].ToLowerInvariant();
            if (t == "center") { originXRatio = 0.5f; originYRatio = 0.5f; return true; }
            if (t == "left") { originXRatio = 0f; originYRatio = 0.5f; return true; }
            if (t == "right") { originXRatio = 1f; originYRatio = 0.5f; return true; }
            if (t == "top") { originXRatio = 0.5f; originYRatio = 0f; return true; }
            if (t == "bottom") { originXRatio = 0.5f; originYRatio = 1f; return true; }
            if (TryParseOriginRatio(t, out var rx)) { originXRatio = rx; originYRatio = 0.5f; return true; }
            return false;
        }

        var t1 = parts[0].ToLowerInvariant();
        var t2 = parts[1].ToLowerInvariant();
        if (t1 == "top" || t1 == "bottom" || t2 == "left" || t2 == "right")
        {
            var tmp = t1; t1 = t2; t2 = tmp;
        }
        return TryParseOriginAxis(t1, isY: false, out originXRatio)
            && TryParseOriginAxis(t2, isY: true, out originYRatio);
    }

    private static bool TryParseOriginAxis(string tok, bool isY, out float ratio)
    {
        if (tok == "center") { ratio = 0.5f; return true; }
        if (!isY && tok == "left") { ratio = 0f; return true; }
        if (!isY && tok == "right") { ratio = 1f; return true; }
        if (isY && tok == "top") { ratio = 0f; return true; }
        if (isY && tok == "bottom") { ratio = 1f; return true; }
        return TryParseOriginRatio(tok, out ratio);
    }

    private static bool TryParseOriginRatio(string tok, out float ratio)
    {
        ratio = 0.5f;
        if (tok.Length > 1 && tok[tok.Length - 1] == '%' &&
            CssValueParser.TryParseNumber(tok.Substring(0, tok.Length - 1), out var pct))
        {
            ratio = pct * 0.01f;
            return true;
        }
        if (tok == "0" || string.Equals(tok, "0px", StringComparison.OrdinalIgnoreCase))
        {
            ratio = 0f;
            return true;
        }
        return false;
    }

    private static bool TryParseTransformPx(string raw, out float px)
    {
        px = 0f;
        var t = raw.Trim();
        if (t.EndsWith("px", StringComparison.OrdinalIgnoreCase))
            return CssValueParser.TryParseNumber(t.Substring(0, t.Length - 2), out px);
        if (CssValueParser.TryParseNumber(t, out var z) && z == 0f) { px = 0f; return true; }
        return false;
    }

    private static bool TryParseTransformScale(string raw, out float scale)
    {
        scale = 1f;
        var t = raw.Trim();
        if (t.Length > 1 && t[t.Length - 1] == '%' && CssValueParser.TryParseNumber(t.Substring(0, t.Length - 1), out var pct))
        {
            scale = pct * 0.01f;
            return true;
        }
        return CssValueParser.TryParseNumber(t, out scale);
    }

    public static bool TryParseAngleDeg(string raw, out float deg)
    {
        deg = 0f;
        var t = raw.Trim();
        if (t.EndsWith("deg", StringComparison.OrdinalIgnoreCase))
            return CssValueParser.TryParseNumber(t.Substring(0, t.Length - 3), out deg);
        if (t.EndsWith("rad", StringComparison.OrdinalIgnoreCase) && CssValueParser.TryParseNumber(t.Substring(0, t.Length - 3), out var rad))
        {
            deg = (float)(rad * (180.0 / Math.PI));
            return true;
        }
        if (t.EndsWith("grad", StringComparison.OrdinalIgnoreCase) && CssValueParser.TryParseNumber(t.Substring(0, t.Length - 4), out var grad))
        {
            deg = grad * 0.9f;
            return true;
        }
        if (t.EndsWith("turn", StringComparison.OrdinalIgnoreCase) && CssValueParser.TryParseNumber(t.Substring(0, t.Length - 4), out var turn))
        {
            deg = turn * 360f;
            return true;
        }
        if (CssValueParser.TryParseNumber(t, out var z) && z == 0f) { deg = 0f; return true; }
        return false;
    }

    public static bool TryParseTimeMs(string raw, out float ms)
    {
        ms = 0f;
        var t = raw.Trim();
        if (t.Length == 0) return false;
        if (t.EndsWith("ms", StringComparison.OrdinalIgnoreCase))
            return CssValueParser.TryParseNumber(t.Substring(0, t.Length - 2), out ms);
        if (t.Length > 1 && (t[t.Length - 1] == 's' || t[t.Length - 1] == 'S') &&
            CssValueParser.TryParseNumber(t.Substring(0, t.Length - 1), out var sec))
        {
            ms = sec * 1000f;
            return true;
        }
        if (CssValueParser.TryParseNumber(t, out var z) && z == 0f) { ms = 0f; return true; }
        return false;
    }

    public static bool TryMapSingleAnimatableProperty(string raw, out string enumExpr)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "none": enumExpr = "global::WowUI.Style.AnimatableProperty.None"; return true;
            case "all": enumExpr = "global::WowUI.Style.AnimatableProperty.All"; return true;
            case "opacity": enumExpr = "global::WowUI.Style.AnimatableProperty.Opacity"; return true;
            case "transform": enumExpr = "global::WowUI.Style.AnimatableProperty.Transform"; return true;
            case "translate-x":
            case "translatex": enumExpr = "global::WowUI.Style.AnimatableProperty.TranslateX"; return true;
            case "translate-y":
            case "translatey": enumExpr = "global::WowUI.Style.AnimatableProperty.TranslateY"; return true;
            case "scale": enumExpr = "(global::WowUI.Style.AnimatableProperty.ScaleX | global::WowUI.Style.AnimatableProperty.ScaleY)"; return true;
            case "scale-x":
            case "scalex": enumExpr = "global::WowUI.Style.AnimatableProperty.ScaleX"; return true;
            case "scale-y":
            case "scaley": enumExpr = "global::WowUI.Style.AnimatableProperty.ScaleY"; return true;
            case "rotate":
            case "rotation": enumExpr = "global::WowUI.Style.AnimatableProperty.RotationDeg"; return true;
            case "background":
            case "background-color": enumExpr = "global::WowUI.Style.AnimatableProperty.Background"; return true;
            case "color": enumExpr = "global::WowUI.Style.AnimatableProperty.Color"; return true;
            case "border-color": enumExpr = "global::WowUI.Style.AnimatableProperty.BorderColor"; return true;
            case "border-radius": enumExpr = "global::WowUI.Style.AnimatableProperty.BorderRadius"; return true;
            case "width": enumExpr = "global::WowUI.Style.AnimatableProperty.Width"; return true;
            case "height": enumExpr = "global::WowUI.Style.AnimatableProperty.Height"; return true;
            case "font-size": enumExpr = "global::WowUI.Style.AnimatableProperty.FontSize"; return true;
            case "padding": enumExpr = "global::WowUI.Style.AnimatableProperty.Padding"; return true;
            case "margin": enumExpr = "global::WowUI.Style.AnimatableProperty.Margin"; return true;
            default: enumExpr = string.Empty; return false;
        }
    }

    public static bool TryParseTransitionPropertyList(string raw, out string combinedEnumExpr)
    {
        combinedEnumExpr = string.Empty;
        var parts = SplitTopLevelCommas(raw);
        if (parts.Count == 0) return false;
        var mapped = new List<string>(parts.Count);
        for (var i = 0; i < parts.Count; i++)
        {
            if (!TryMapSingleAnimatableProperty(parts[i], out var e)) return false;
            mapped.Add(e);
        }
        combinedEnumExpr = mapped.Count == 1 ? mapped[0] : "(" + string.Join(" | ", mapped) + ")";
        return true;
    }

    public static bool TryParseEasingExpr(string raw, out string expr)
    {
        expr = string.Empty;
        var t = raw.Trim();
        switch (t.ToLowerInvariant())
        {
            case "linear": expr = "global::WowUI.Style.CssEasing.Linear"; return true;
            case "ease": expr = "global::WowUI.Style.CssEasing.Ease"; return true;
            case "ease-in": expr = "global::WowUI.Style.CssEasing.EaseIn"; return true;
            case "ease-out": expr = "global::WowUI.Style.CssEasing.EaseOut"; return true;
            case "ease-in-out": expr = "global::WowUI.Style.CssEasing.EaseInOut"; return true;
            case "step-start": expr = "global::WowUI.Style.CssEasing.StepStart"; return true;
            case "step-end": expr = "global::WowUI.Style.CssEasing.StepEnd"; return true;
        }

        if (StartsWithFunction(t, "cubic-bezier") && t[t.Length - 1] == ')')
        {
            var inner = t.Substring("cubic-bezier(".Length, t.Length - "cubic-bezier(".Length - 1);
            var args = SplitTopLevelCommas(inner);
            if (args.Count == 4 &&
                CssValueParser.TryParseNumber(args[0], out var x1) && x1 >= 0f && x1 <= 1f &&
                CssValueParser.TryParseNumber(args[1], out var y1) &&
                CssValueParser.TryParseNumber(args[2], out var x2) && x2 >= 0f && x2 <= 1f &&
                CssValueParser.TryParseNumber(args[3], out var y2))
            {
                expr = $"global::WowUI.Style.CssEasing.CubicBezier({FormatFloat(x1)}, {FormatFloat(y1)}, {FormatFloat(x2)}, {FormatFloat(y2)})";
                return true;
            }
            return false;
        }

        if (StartsWithFunction(t, "steps") && t[t.Length - 1] == ')')
        {
            var inner = t.Substring("steps(".Length, t.Length - "steps(".Length - 1);
            var args = SplitTopLevelCommas(inner);
            if (args.Count is 1 or 2 && TryParseInt(args[0], out var count) && count >= 1)
            {
                var stepPos = "global::WowUI.Style.CssStepPosition.JumpEnd";
                if (args.Count == 2)
                {
                    switch (args[1].Trim().ToLowerInvariant())
                    {
                        case "start":
                        case "jump-start": stepPos = "global::WowUI.Style.CssStepPosition.JumpStart"; break;
                        case "end":
                        case "jump-end": stepPos = "global::WowUI.Style.CssStepPosition.JumpEnd"; break;
                        case "jump-none": stepPos = "global::WowUI.Style.CssStepPosition.JumpNone"; break;
                        case "jump-both": stepPos = "global::WowUI.Style.CssStepPosition.JumpBoth"; break;
                        default: return false;
                    }
                }
                expr = $"global::WowUI.Style.CssEasing.Steps({count.ToString(CultureInfo.InvariantCulture)}, {stepPos})";
                return true;
            }
            return false;
        }

        return false;
    }

    public static bool TryParseTransitionShorthand(string raw)
    {
        var t = raw.Trim();
        if (t.Length == 0) return false;
        if (string.Equals(t, "none", StringComparison.OrdinalIgnoreCase)) return true;

        var items = SplitTopLevelCommas(t);
        if (items.Count == 0) return false;
        for (var i = 0; i < items.Count; i++)
        {
            var parts = SplitTopLevelWhitespace(items[i]);
            if (parts.Count == 0) return false;
            var hasProp = false;
            var timeCount = 0;
            var hasEase = false;
            for (var p = 0; p < parts.Count; p++)
            {
                var tok = parts[p];
                if (TryParseTimeMs(tok, out var ms))
                {
                    if (timeCount == 0 && ms < 0f) return false;
                    timeCount++;
                    if (timeCount > 2) return false;
                }
                else if (!hasEase && TryParseEasingExpr(tok, out _))
                {
                    hasEase = true;
                }
                else if (!hasProp && TryMapSingleAnimatableProperty(tok, out _))
                {
                    hasProp = true;
                }
                else
                {
                    return false;
                }
            }
        }
        return true;
    }

    public static bool TryParseAnimationIterationCount(string raw, out string expr)
    {
        var t = raw.Trim();
        if (string.Equals(t, "infinite", StringComparison.OrdinalIgnoreCase))
        {
            expr = "float.PositiveInfinity";
            return true;
        }
        if (TryParseNonNegativeNumber(t, out var n))
        {
            expr = FormatFloat(n);
            return true;
        }
        expr = string.Empty;
        return false;
    }

    public static bool TryMapAnimationDirection(string raw, out string enumExpr)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "normal": enumExpr = "global::WowUI.Style.AnimationDirection.Normal"; return true;
            case "reverse": enumExpr = "global::WowUI.Style.AnimationDirection.Reverse"; return true;
            case "alternate": enumExpr = "global::WowUI.Style.AnimationDirection.Alternate"; return true;
            case "alternate-reverse": enumExpr = "global::WowUI.Style.AnimationDirection.AlternateReverse"; return true;
            default: enumExpr = string.Empty; return false;
        }
    }

    public static bool TryMapAnimationFillMode(string raw, out string enumExpr)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "none": enumExpr = "global::WowUI.Style.AnimationFillMode.None"; return true;
            case "forwards": enumExpr = "global::WowUI.Style.AnimationFillMode.Forwards"; return true;
            case "backwards": enumExpr = "global::WowUI.Style.AnimationFillMode.Backwards"; return true;
            case "both": enumExpr = "global::WowUI.Style.AnimationFillMode.Both"; return true;
            default: enumExpr = string.Empty; return false;
        }
    }

    public static bool TryMapAnimationPlayState(string raw, out string enumExpr)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "running": enumExpr = "global::WowUI.Style.AnimationPlayState.Running"; return true;
            case "paused": enumExpr = "global::WowUI.Style.AnimationPlayState.Paused"; return true;
            default: enumExpr = string.Empty; return false;
        }
    }

    public static bool TryParseAnimationShorthand(string raw)
    {
        var t = raw.Trim();
        if (t.Length == 0) return false;
        if (string.Equals(t, "none", StringComparison.OrdinalIgnoreCase)) return true;

        var items = SplitTopLevelCommas(t);
        if (items.Count == 0) return false;
        var parts = SplitTopLevelWhitespace(items[0]);
        if (parts.Count == 0) return false;

        var timeCount = 0;
        var hasEase = false;
        var hasIter = false;
        var hasDir = false;
        var hasFill = false;
        var hasPlay = false;
        var hasName = false;
        for (var i = 0; i < parts.Count; i++)
        {
            var tok = parts[i];
            if (TryParseTimeMs(tok, out var ms))
            {
                if (timeCount == 0 && ms < 0f) return false;
                timeCount++;
                if (timeCount > 2) return false;
            }
            else if (!hasEase && TryParseEasingExpr(tok, out _)) hasEase = true;
            else if (!hasIter && TryParseAnimationIterationCount(tok, out _)) hasIter = true;
            else if (!hasDir && TryMapAnimationDirection(tok, out _)) hasDir = true;
            else if (!hasFill && TryMapAnimationFillMode(tok, out _)) hasFill = true;
            else if (!hasPlay && TryMapAnimationPlayState(tok, out _)) hasPlay = true;
            else if (!hasName) hasName = true;
            else return false;
        }
        return hasName;
    }

    // =========================================================================
    // Shared Tokenization & Formatting Helpers
    // =========================================================================

    public static bool IsSingleBraceExpression(string raw)
    {
        var t = raw.Trim();
        if (t.Length < 2 || t[0] != '{' || t[t.Length - 1] != '}') return false;
        var pos = 0;
        return WowUiLexer.TrySkipBalancedBraces(t, ref pos, t.Length) && pos == t.Length;
    }

    public static string UnwrapBraces(string expr)
    {
        var t = expr.Trim();
        if (t.Length >= 2 && t[0] == '{' && t[t.Length - 1] == '}')
        {
            return t.Substring(1, t.Length - 2).Trim();
        }
        return t;
    }

    public static List<string> SplitTopLevelWhitespace(string raw)
    {
        var parts = new List<string>(4);
        var pos = 0;
        var len = raw.Length;
        while (pos < len)
        {
            while (pos < len && char.IsWhiteSpace(raw[pos])) pos++;
            if (pos >= len) break;
            var start = pos;
            var brace = 0;
            var paren = 0;
            var quote = '\0';
            while (pos < len)
            {
                var c = raw[pos];
                if (quote != '\0')
                {
                    if (c == '\\' && pos + 1 < len) { pos += 2; continue; }
                    if (c == quote) quote = '\0';
                    pos++;
                    continue;
                }
                if (c == '"' || c == '\'') quote = c;
                else if (c == '{') brace++;
                else if (c == '}' && brace > 0) brace--;
                else if (c == '(') paren++;
                else if (c == ')' && paren > 0) paren--;
                else if (brace == 0 && paren == 0 && char.IsWhiteSpace(c)) break;
                pos++;
            }
            parts.Add(raw.Substring(start, pos - start));
        }
        return parts;
    }

    public static List<string> SplitTopLevelCommas(string raw)
    {
        var parts = new List<string>(4);
        var start = 0;
        var brace = 0;
        var paren = 0;
        var quote = '\0';
        for (var i = 0; i < raw.Length; i++)
        {
            var c = raw[i];
            if (quote != '\0')
            {
                if (c == '\\' && i + 1 < raw.Length) { i++; continue; }
                if (c == quote) quote = '\0';
                continue;
            }
            if (c == '"' || c == '\'') quote = c;
            else if (c == '{') brace++;
            else if (c == '}' && brace > 0) brace--;
            else if (c == '(') paren++;
            else if (c == ')' && paren > 0) paren--;
            else if (c == ',' && brace == 0 && paren == 0)
            {
                parts.Add(raw.Substring(start, i - start).Trim());
                start = i + 1;
            }
        }
        if (start <= raw.Length)
        {
            var tail = raw.Substring(start).Trim();
            if (tail.Length > 0 || parts.Count > 0)
            {
                parts.Add(tail);
            }
        }
        return parts;
    }

    private static bool TryParseInt(string raw, out int value)
        => int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

    private static bool TryParseNonNegativeNumber(string raw, out float value)
        => CssValueParser.TryParseNumber(raw, out value) && value >= 0f;

    private static bool IsValidColorOrCurrentColor(string raw)
        => IsSingleBraceExpression(raw)
        || CssValueParser.IsCurrentColor(raw)
        || CssValueParser.TryParseColor(raw, out _, out _, out _, out _);

    private static bool IsValidSingleLengthToken(string raw, bool allowAuto, bool allowBorderWidthKeywords)
    {
        var t = raw.Trim();
        if (t.Length == 0) return false;
        if (IsSingleBraceExpression(t)) return true;
        if (allowBorderWidthKeywords &&
            (string.Equals(t, "thin", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(t, "medium", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(t, "thick", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }
        if (CssValueParser.TryParseLength(t, out var len))
        {
            return allowAuto || len.Kind != ParsedCssLengthKind.Auto;
        }
        return false;
    }

    private static bool IsValidBoxLengthList(string raw, int minTokens, int maxTokens, bool allowAuto, bool allowBorderWidthKeywords = false)
    {
        var parts = SplitTopLevelWhitespace(raw);
        if (parts.Count < minTokens || parts.Count > maxTokens) return false;
        for (var i = 0; i < parts.Count; i++)
        {
            if (!IsValidSingleLengthToken(parts[i], allowAuto, allowBorderWidthKeywords))
            {
                return false;
            }
        }
        return true;
    }

    private static bool TryParseNonNegativeUnit(string s, string unit, out float value)
    {
        value = 0f;
        if (s.Length <= unit.Length || !s.EndsWith(unit, StringComparison.OrdinalIgnoreCase)) return false;
        var num = s.Substring(0, s.Length - unit.Length).Trim();
        return float.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && !float.IsNaN(value) && !float.IsInfinity(value)
            && value >= 0f;
    }

    private static bool StartsWithFunction(string token, string fn)
        => token.Length > fn.Length + 1
        && token.StartsWith(fn, StringComparison.OrdinalIgnoreCase)
        && token[fn.Length] == '(';

    private static int FindTopLevelChar(string s, char target)
    {
        var depth = 0;
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (c == '(') depth++;
            else if (c == ')')
            {
                depth--;
                if (depth < 0) return -1;
            }
            else if (c == target && depth == 0) return i;
        }
        return -1;
    }

    private static bool ReadTopLevelGridToken(string s, ref int pos, out string token)
    {
        token = string.Empty;
        var start = pos;
        var depth = 0;
        while (pos < s.Length)
        {
            var c = s[pos];
            if (c == '(') { depth++; pos++; }
            else if (c == ')')
            {
                depth--;
                if (depth < 0) return false;
                pos++;
            }
            else if (char.IsWhiteSpace(c) && depth == 0) break;
            else pos++;
        }
        if (depth != 0 || pos == start) return false;
        token = s.Substring(start, pos - start);
        return true;
    }

    private static bool TryFormatColorExpr(string raw, out string expr)
    {
        expr = string.Empty;
        if (raw.Length > 0 && raw[0] == '#' && (raw.Length == 7 || raw.Length == 9) &&
            CssValueParser.TryParseColor(raw, out _, out _, out _, out _))
        {
            expr = $"ColorRgba.FromHex(\"{raw}\")";
            return true;
        }
        if (CssValueParser.TryParseColor(raw, out var r, out var g, out var b, out var a))
        {
            expr = $"new ColorRgba({r}, {g}, {b}, {a})";
            return true;
        }
        return false;
    }

    private static string FormatCssLengthArg(string raw)
    {
        if (IsSingleBraceExpression(raw))
        {
            return $"CssLength.Px({UnwrapBraces(raw)})";
        }
        if (CssValueParser.TryParseLength(raw, out var parsed))
        {
            return FormatCssLengthCtor(parsed);
        }
        var stripped = raw.EndsWith("px", StringComparison.OrdinalIgnoreCase)
            ? raw.Substring(0, raw.Length - 2)
            : raw;
        return float.TryParse(stripped, NumberStyles.Float, CultureInfo.InvariantCulture, out var f)
            ? $"CssLength.Px({FormatFloat(f)})"
            : "CssLength.Zero";
    }

    internal static string FormatCssLengthCtor(ParsedCssLength len) => len.Kind switch
    {
        ParsedCssLengthKind.Px => $"CssLength.Px({FormatFloat(len.Px)})",
        ParsedCssLengthKind.Percent => $"CssLength.Percent({FormatFloat(len.Percent)})",
        ParsedCssLengthKind.Em => $"CssLength.Em({FormatFloat(len.Em)})",
        ParsedCssLengthKind.Rem => $"CssLength.Rem({FormatFloat(len.Rem)})",
        ParsedCssLengthKind.Vw => $"CssLength.Vw({FormatFloat(len.Px)})",
        ParsedCssLengthKind.Vh => $"CssLength.Vh({FormatFloat(len.Px)})",
        ParsedCssLengthKind.Vmin => $"CssLength.Vmin({FormatFloat(len.Px)})",
        ParsedCssLengthKind.Vmax => $"CssLength.Vmax({FormatFloat(len.Px)})",
        ParsedCssLengthKind.Auto => "CssLength.Auto",
        ParsedCssLengthKind.Calc => $"CssLength.Calc({FormatFloat(len.Px)}, {FormatFloat(len.Percent)}, {FormatFloat(len.Em)}, {FormatFloat(len.Rem)})",
        ParsedCssLengthKind.MathFunc => $"CssLength.Parse(\"{EscapeCSharpString(len.RawMathExpr ?? "0px")}\")",
        _ => "CssLength.Zero"
    };

    private static string FormatFloat(float value)
    {
        if (value == 0f) value = 0f;
        return value.ToString(CultureInfo.InvariantCulture) + "f";
    }
}
