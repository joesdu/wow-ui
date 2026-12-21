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
        "margin",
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
        "border-color",
        "border-top-color",
        "border-right-color",
        "border-bottom-color",
        "border-left-color",
        "border-radius",
        "background",
        "background-color",
        "background-image",
        "color",
        "font-family",
        "font-size",
        "font-weight",
        "line-height",
        "text-align",
        "white-space",
        "text-overflow",
        "direction",
        "opacity",
        "box-shadow",

        // Shared Flexbox properties (WowUI.Style + WowUI.Layout ExtendedLayoutStyle)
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
        "grid-auto-rows",
        "grid-auto-columns",
        "grid-auto-flow",
        "grid-column",
        "grid-row",
        "grid-column-start",
        "grid-column-end",
        "grid-row-start",
        "grid-row-end",
        "justify-items",
        "justify-self"
    };

    private static readonly HashSet<string> ExtendedOnlyProperties = new HashSet<string>(StringComparer.Ordinal)
    {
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
        "grid-auto-rows",
        "grid-auto-columns",
        "grid-auto-flow",
        "grid-column",
        "grid-row",
        "grid-column-start",
        "grid-column-end",
        "grid-row-start",
        "grid-row-end",
        "justify-items",
        "justify-self"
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
        return SupportedProperties.Contains(propertyName!.Trim().ToLowerInvariant());
    }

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

                if (IsSingleBraceExpression(raw))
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
        if (prop == "flex-direction")
        {
            return string.Equals(raw, "row-reverse", StringComparison.OrdinalIgnoreCase)
                || string.Equals(raw, "column-reverse", StringComparison.OrdinalIgnoreCase);
        }

        if (prop == "justify-content")
        {
            return !string.Equals(raw, "center", StringComparison.OrdinalIgnoreCase)
                && TryMapJustifyContent(raw, out _);
        }

        if (prop == "align-items")
        {
            return !string.Equals(raw, "center", StringComparison.OrdinalIgnoreCase)
                && TryMapAlignItems(raw, out _);
        }

        if (prop == "gap")
        {
            return !IsSingleBraceExpression(raw) && SplitTopLevelWhitespace(raw).Count == 2;
        }

        if (prop == "margin")
        {
            return TryParseMarginAuto(raw, out _, out _);
        }

        return false;
    }

    public static bool DeclarationAppliesInExtendedLayout(WowCssDeclaration decl)
    {
        var prop = decl.Property.Trim().ToLowerInvariant();
        return ExtendedOnlyProperties.Contains(prop)
            || prop == "flex-direction"
            || prop == "justify-content"
            || prop == "align-items"
            || prop == "gap"
            || prop == "margin";
    }

    // =========================================================================
    // Static Value Validation (WOW011 warnings)
    // =========================================================================

    private static string? ValidateStaticValue(string prop, string raw)
    {
        switch (prop)
        {
            case "display":
                return TryMapDisplay(raw, out _) ? null : "expected 'flex' or 'grid'.";
            case "flex-direction":
                return TryMapFlexDirection(raw, out _) ? null : "expected 'row', 'column', 'row-reverse', or 'column-reverse'.";
            case "flex-wrap":
                return TryMapFlexWrap(raw, out _) ? null : "expected 'nowrap', 'wrap', or 'wrap-reverse'.";
            case "justify-content":
                return TryMapJustifyContent(raw, out _) ? null : "expected 'flex-start', 'start', 'center', 'flex-end', 'end', 'space-between', 'space-around', or 'space-evenly'.";
            case "align-items":
            case "justify-items":
                return TryMapAlignItems(raw, out _) ? null : "expected 'stretch', 'flex-start', 'start', 'center', 'flex-end', or 'end'.";
            case "align-self":
            case "justify-self":
                return TryMapAlignSelf(raw, out _) ? null : "expected 'auto', 'stretch', 'flex-start', 'start', 'center', 'flex-end', or 'end'.";
            case "align-content":
                return TryMapAlignContent(raw, out _) ? null : "expected 'stretch', 'flex-start', 'start', 'center', 'flex-end', 'end', 'space-between', 'space-around', or 'space-evenly'.";
            case "overflow":
                return TryMapOverflowShorthand(raw, out _, out _) ? null : "expected 'visible', 'hidden', 'scroll', or 'auto' (1 or 2 values).";
            case "overflow-x":
            case "overflow-y":
                return TryMapOverflow(raw, out _) ? null : "expected 'visible', 'hidden', 'scroll', or 'auto'.";
            case "position":
                return TryMapPosition(raw, out _) ? null : "expected 'static', 'relative', 'absolute', or 'fixed'.";
            case "grid-auto-flow":
                return TryMapGridAutoFlow(raw, out _) ? null : "expected 'row' or 'column'.";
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
                return TryParseBorderShorthand(raw, out _, out _) ? null : "expected '<width> <style> <color>' or 'none'.";
            case "background":
                return IsGradientFunction(raw)
                    ? (TryParseBackgroundGradient(raw, out _) ? null : "expected a valid 'linear-gradient(...)' or 'radial-gradient(...)' expression.")
                    : null;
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

    public static bool TryMapDisplay(string raw, out string enumExpr)
    {
        if (string.Equals(raw, "flex", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.LayoutDisplayMode.Flex";
            return true;
        }
        if (string.Equals(raw, "grid", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.LayoutDisplayMode.Grid";
            return true;
        }
        enumExpr = string.Empty;
        return false;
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
        enumExpr = string.Empty;
        return false;
    }

    public static bool TryMapGridAutoFlow(string raw, out string enumExpr)
    {
        if (string.Equals(raw, "row", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.GridAutoFlow.Row";
            return true;
        }
        if (string.Equals(raw, "column", StringComparison.OrdinalIgnoreCase))
        {
            enumExpr = "global::WowUI.Layout.GridAutoFlow.Column";
            return true;
        }
        enumExpr = string.Empty;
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
    /// Parses CSS <c>border</c> shorthand (e.g. <c>1px solid #d9d9d9</c>, <c>2px solid {token.ColorBorder}</c>,
    /// <c>{token.LineWidth} solid {token.ColorBorder}</c>, <c>none</c>).
    /// </summary>
    public static bool TryParseBorderShorthand(string raw, out string? widthExpr, out string? colorExpr)
    {
        widthExpr = null;
        colorExpr = null;

        var t = raw.Trim();
        if (t.Length == 0) return false;

        if (string.Equals(t, "none", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(t, "0", StringComparison.Ordinal))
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

            if (CssValueParser.TryParseLength(tok, out var parsedLen))
            {
                if (widthExpr != null) return false;
                widthExpr = parsedLen.Kind == ParsedCssLengthKind.Px
                    ? FormatFloat(parsedLen.Px)
                    : FormatCssLengthCtor(parsedLen);
                continue;
            }

            if (TryFormatColorExpr(tok, out var parsedColor))
            {
                if (colorExpr != null) return false;
                colorExpr = parsedColor;
                continue;
            }

            return false;
        }

        // Resolve dynamic {token.*} slots in border shorthand
        for (var i = 0; i < dynamicTokens.Count; i++)
        {
            var dyn = dynamicTokens[i];
            if (widthExpr == null && colorExpr == null)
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
            else if (colorExpr == null)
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

        return widthExpr != null || colorExpr != null;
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
        ParsedCssLengthKind.Auto => "CssLength.Auto",
        ParsedCssLengthKind.Calc => $"CssLength.Calc({FormatFloat(len.Px)}, {FormatFloat(len.Percent)}, {FormatFloat(len.Em)}, {FormatFloat(len.Rem)})",
        _ => "CssLength.Zero"
    };

    private static string FormatFloat(float value)
    {
        if (value == 0f) value = 0f;
        return value.ToString(CultureInfo.InvariantCulture) + "f";
    }
}
