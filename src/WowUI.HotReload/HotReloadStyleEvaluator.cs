using System.Diagnostics;
using System.Globalization;
using WowUI.Compiler.Core;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.HotReload;

/// <summary>Classifies an edit to a .wowui single-file component.</summary>
public enum WowUiChangeClassification : byte
{
    /// <summary>No semantic change across directives, script, template, or style.</summary>
    Unchanged = 0,

    /// <summary>Only the &lt;style&gt; section changed; eligible for sub-100ms zero-remount stylesheet hot swap.</summary>
    StyleOnly = 1,

    /// <summary>Directives, &lt;script&gt;, &lt;template&gt;, or style attributes changed; requires full remount.</summary>
    Structural = 2,

    /// <summary>The updated .wowui source contains fatal parse errors; retain previous valid UI and styles.</summary>
    ParseError = 3
}

/// <summary>Diagnostic produced while parsing or evaluating a hot-reloaded &lt;style&gt; block.</summary>
public readonly record struct HotReloadStyleDiagnostic(string Code, string Message, int Line);

/// <summary>Result of evaluating a .wowui &lt;style&gt; section into a <see cref="ResolvedStyleSheet"/>.</summary>
public sealed class HotReloadStyleEvaluationResult
{
    public HotReloadStyleEvaluationResult(
        bool succeeded,
        ResolvedStyleSheet? styleSheet,
        IReadOnlyList<HotReloadStyleDiagnostic> diagnostics,
        double elapsedMs)
    {
        Succeeded = succeeded;
        StyleSheet = styleSheet;
        Diagnostics = diagnostics;
        ElapsedMs = elapsedMs;
    }

    /// <summary>True when a valid <see cref="ResolvedStyleSheet"/> was produced.</summary>
    public bool Succeeded { get; }

    /// <summary>Evaluated stylesheet when <see cref="Succeeded"/> is true; otherwise null.</summary>
    public ResolvedStyleSheet? StyleSheet { get; }

    /// <summary>Any parse or evaluation diagnostics collected while evaluating &lt;style&gt;.</summary>
    public IReadOnlyList<HotReloadStyleDiagnostic> Diagnostics { get; }

    /// <summary>Parse + evaluation wall time in milliseconds.</summary>
    public double ElapsedMs { get; }
}

/// <summary>
/// 100% reflection-free runtime evaluator for .wowui &lt;style&gt; sections backed by <see cref="WowUiParser"/>.
/// Resolves {token.*} expressions against the active <see cref="AliasToken"/> via a compiled static switch table.
/// </summary>
public static class HotReloadStyleEvaluator
{
    /// <summary>
    /// Compares two pre-parsed <see cref="WowUiDocument"/> snapshots to determine whether only &lt;style&gt; changed.
    /// </summary>
    public static WowUiChangeClassification ClassifyChange(WowUiDocument previousDocument, WowUiDocument nextDocument)
    {
        ArgumentNullException.ThrowIfNull(previousDocument);
        ArgumentNullException.ThrowIfNull(nextDocument);

        for (var i = 0; i < nextDocument.Diagnostics.Count; i++)
        {
            if (nextDocument.Diagnostics[i].Severity == WowDiagnosticSeverity.Error)
            {
                return WowUiChangeClassification.ParseError;
            }
        }

        if (!HasSameStructuralSections(previousDocument, nextDocument))
        {
            return WowUiChangeClassification.Structural;
        }

        return string.Equals(NormalizeText(previousDocument.StyleRaw), NormalizeText(nextDocument.StyleRaw), StringComparison.Ordinal)
            ? WowUiChangeClassification.Unchanged
            : WowUiChangeClassification.StyleOnly;
    }

    /// <summary>
    /// Compares two versions of a .wowui file to determine whether only &lt;style&gt; changed.
    /// </summary>
    public static WowUiChangeClassification ClassifyChange(string previousSource, string nextSource, string filePath = "Component.wowui")
    {
        ArgumentNullException.ThrowIfNull(previousSource);
        ArgumentNullException.ThrowIfNull(nextSource);

        if (string.Equals(previousSource, nextSource, StringComparison.Ordinal))
        {
            return WowUiChangeClassification.Unchanged;
        }

        var prevDoc = WowUiParser.Parse(filePath, previousSource);
        var nextDoc = WowUiParser.Parse(filePath, nextSource);
        return ClassifyChange(prevDoc, nextDoc);
    }

    /// <summary>
    /// Parses a .wowui document and evaluates its &lt;style&gt; rules against <paramref name="theme"/>
    /// without reflection or code generation.
    /// </summary>
    public static HotReloadStyleEvaluationResult EvaluateStyle(
        string filePath,
        string source,
        ushort scopeId,
        in ResolvedTheme theme)
    {
        ArgumentNullException.ThrowIfNull(filePath);
        ArgumentNullException.ThrowIfNull(source);

        var t0 = Stopwatch.GetTimestamp();
        var doc = WowUiParser.Parse(filePath, source);
        return EvaluateDocument(doc, scopeId, in theme, t0);
    }

    /// <summary>
    /// Evaluates a pre-parsed <see cref="WowUiDocument"/>'s &lt;style&gt; rules against <paramref name="theme"/>
    /// without re-parsing the source file.
    /// </summary>
    public static HotReloadStyleEvaluationResult EvaluateDocument(
        WowUiDocument doc,
        ushort scopeId,
        in ResolvedTheme theme)
    {
        ArgumentNullException.ThrowIfNull(doc);
        return EvaluateDocument(doc, scopeId, in theme, Stopwatch.GetTimestamp());
    }

    private static HotReloadStyleEvaluationResult EvaluateDocument(
        WowUiDocument doc,
        ushort scopeId,
        in ResolvedTheme theme,
        long startTimestamp)
    {
        var diagnostics = new List<HotReloadStyleDiagnostic>();
        var hasFatalError = false;

        for (var i = 0; i < doc.Diagnostics.Count; i++)
        {
            var d = doc.Diagnostics[i];
            diagnostics.Add(new HotReloadStyleDiagnostic(d.Code, d.Message, d.Line));
            if (d.Severity == WowDiagnosticSeverity.Error)
            {
                hasFatalError = true;
            }
        }

        if (hasFatalError)
        {
            return new HotReloadStyleEvaluationResult(
                succeeded: false,
                styleSheet: null,
                diagnostics: diagnostics,
                elapsedMs: ElapsedMs(startTimestamp, Stopwatch.GetTimestamp()));
        }

        if (!HasBalancedBraces(doc.StyleRaw))
        {
            diagnostics.Add(new HotReloadStyleDiagnostic(
                "WOWHR01",
                "Unbalanced braces in <style> block; keeping previous valid stylesheet.",
                doc.StyleStartLine));
            return new HotReloadStyleEvaluationResult(
                succeeded: false,
                styleSheet: null,
                diagnostics: diagnostics,
                elapsedMs: ElapsedMs(startTimestamp, Stopwatch.GetTimestamp()));
        }

        var effectiveScopeId = doc.StyleScoped ? scopeId : (ushort)0;
        var builder = new StyleSheetBuilder(effectiveScopeId, theme.ThemeHash);
        var token = theme.Alias;
        var isCustomComponentToken = !string.IsNullOrWhiteSpace(doc.StyleTokenType)
            && !string.Equals(doc.StyleTokenType.Trim(), "AliasToken", StringComparison.Ordinal)
            && !string.Equals(doc.StyleTokenType.Trim(), "MapToken", StringComparison.Ordinal)
            && !string.Equals(doc.StyleTokenType.Trim(), "SeedToken", StringComparison.Ordinal);

        for (var i = 0; i < doc.CssRules.Count; i++)
        {
            var rule = doc.CssRules[i];
            if (rule.Declarations.Count == 0) continue;

            if (!StyleSelector.TryParseList(rule.Selector, out var selectors, out var selectorError) || selectors is null)
            {
                diagnostics.Add(new HotReloadStyleDiagnostic(
                    "WOWHR02",
                    $"Invalid CSS selector '{rule.Selector}': {selectorError}",
                    rule.Line));
                hasFatalError = true;
                continue;
            }

            for (var s = 0; s < selectors.Length; s++)
            {
                var rb = builder.Rule(selectors[s]);
                if (!ApplyDeclarations(rb, rule.Declarations, in token, isCustomComponentToken, diagnostics))
                {
                    hasFatalError = true;
                }
            }
        }

        if (hasFatalError)
        {
            return new HotReloadStyleEvaluationResult(
                succeeded: false,
                styleSheet: null,
                diagnostics: diagnostics,
                elapsedMs: ElapsedMs(startTimestamp, Stopwatch.GetTimestamp()));
        }

        var sheet = builder.Build();
        return new HotReloadStyleEvaluationResult(
            succeeded: true,
            styleSheet: sheet,
            diagnostics: diagnostics,
            elapsedMs: ElapsedMs(startTimestamp, Stopwatch.GetTimestamp()));
    }

    private static bool HasSameStructuralSections(WowUiDocument a, WowUiDocument b)
    {
        if (!string.Equals(a.Namespace, b.Namespace, StringComparison.Ordinal)) return false;
        if (a.StyleScoped != b.StyleScoped) return false;
        if (!string.Equals(a.StyleTokenType, b.StyleTokenType, StringComparison.Ordinal)) return false;
        if (!string.Equals(a.StyleLang, b.StyleLang, StringComparison.Ordinal)) return false;
        if (!string.Equals(a.BaseType, b.BaseType, StringComparison.Ordinal)) return false;
        if (!string.Equals(a.StyleKeyName, b.StyleKeyName, StringComparison.Ordinal)) return false;
        if (a.CodeBehindHooks != b.CodeBehindHooks) return false;
        if (!string.Equals(NormalizeText(a.ScriptCode), NormalizeText(b.ScriptCode), StringComparison.Ordinal)) return false;
        if (!string.Equals(NormalizeText(a.TemplateRaw), NormalizeText(b.TemplateRaw), StringComparison.Ordinal)) return false;

        if (a.Usings.Count != b.Usings.Count) return false;
        for (var i = 0; i < a.Usings.Count; i++)
        {
            if (!string.Equals(a.Usings[i], b.Usings[i], StringComparison.Ordinal)) return false;
        }

        if (a.Imports.Count != b.Imports.Count) return false;
        for (var i = 0; i < a.Imports.Count; i++)
        {
            if (!string.Equals(a.Imports[i].Alias, b.Imports[i].Alias, StringComparison.Ordinal) ||
                !string.Equals(a.Imports[i].Target, b.Imports[i].Target, StringComparison.Ordinal))
            {
                return false;
            }
        }

        if (a.TypeParams.Count != b.TypeParams.Count) return false;
        for (var i = 0; i < a.TypeParams.Count; i++)
        {
            if (!string.Equals(a.TypeParams[i].Name, b.TypeParams[i].Name, StringComparison.Ordinal) ||
                !string.Equals(a.TypeParams[i].ConstraintClause, b.TypeParams[i].ConstraintClause, StringComparison.Ordinal))
            {
                return false;
            }
        }

        if (a.Params.Count != b.Params.Count) return false;
        for (var i = 0; i < a.Params.Count; i++)
        {
            var pa = a.Params[i];
            var pb = b.Params[i];
            if (!string.Equals(pa.TypeName, pb.TypeName, StringComparison.Ordinal) ||
                !string.Equals(pa.PropertyName, pb.PropertyName, StringComparison.Ordinal) ||
                !string.Equals(pa.DefaultExpression, pb.DefaultExpression, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static string NormalizeText(string text)
        => text.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();

    private static bool HasBalancedBraces(string css)
    {
        var depth = 0;
        var inBlockComment = false;
        var inLineComment = false;
        var quote = '\0';
        for (var i = 0; i < css.Length; i++)
        {
            var ch = css[i];
            if (inLineComment)
            {
                if (ch == '\r' || ch == '\n') inLineComment = false;
                continue;
            }
            if (inBlockComment)
            {
                if (i + 1 < css.Length && ch == '*' && css[i + 1] == '/')
                {
                    inBlockComment = false;
                    i++;
                }
                continue;
            }
            if (quote != '\0')
            {
                if (ch == '\\' && i + 1 < css.Length) { i++; continue; }
                if (ch == quote) quote = '\0';
                continue;
            }

            if (ch == '"' || ch == '\'')
            {
                quote = ch;
                continue;
            }
            if (i + 1 < css.Length && ch == '/' && css[i + 1] == '*')
            {
                inBlockComment = true;
                i++;
                continue;
            }
            if (i + 1 < css.Length && ch == '/' && css[i + 1] == '/')
            {
                inLineComment = true;
                i++;
                continue;
            }

            if (ch == '{') depth++;
            else if (ch == '}')
            {
                depth--;
                if (depth < 0) return false;
            }
        }

        return depth == 0 && !inBlockComment && quote == '\0';
    }

    private static bool ApplyDeclarations(
        StyleSheetBuilder.RuleBuilder rb,
        List<WowCssDeclaration> declarations,
        in AliasToken token,
        bool isCustomComponentToken,
        List<HotReloadStyleDiagnostic> diagnostics)
    {
        var hasExplicitBorderColor = false;
        ColorRgba explicitBorderColor = default;
        var hasBorderWidth = false;
        CssLength borderWidth = default;
        var noFatalTokenError = true;

        void RecordValueDiag(string propName, string rawValue, int line)
        {
            if (isCustomComponentToken && rawValue.Contains("token.", StringComparison.Ordinal))
            {
                diagnostics.Add(new HotReloadStyleDiagnostic(
                    "WOWHR04",
                    $"Custom component token expression '{rawValue}' for '{propName}' requires full hot reload; keeping previous valid stylesheet.",
                    line));
                noFatalTokenError = false;
                return;
            }
            diagnostics.Add(new HotReloadStyleDiagnostic("WOWHR03", $"Invalid {propName} '{rawValue}'.", line));
        }

        for (var i = 0; i < declarations.Count; i++)
        {
            var d = declarations[i];
            var prop = d.Property.Trim().ToLowerInvariant();
            var raw = d.RawValue.Trim();

            switch (prop)
            {
                case "flex-direction":
                    if (string.Equals(raw, "row", StringComparison.OrdinalIgnoreCase)) rb.FlexRow();
                    else if (string.Equals(raw, "column", StringComparison.OrdinalIgnoreCase)) rb.FlexColumn();
                    else diagnostics.Add(new HotReloadStyleDiagnostic("WOWHR03", $"Unknown flex-direction '{raw}'.", d.Line));
                    break;

                case "width":
                    if (TryEvaluateLength(raw, in token, out var w)) rb.Width(w);
                    else RecordValueDiag("width", raw, d.Line);
                    break;

                case "height":
                    if (TryEvaluateLength(raw, in token, out var h)) rb.Height(h);
                    else RecordValueDiag("height", raw, d.Line);
                    break;

                case "gap":
                    if (TryEvaluateLength(raw, in token, out var gap)) rb.Gap(gap);
                    else RecordValueDiag("gap", raw, d.Line);
                    break;

                case "flex-grow":
                    if (TryEvaluateFloat(raw, in token, out var grow)) rb.FlexGrow(grow);
                    else RecordValueDiag("flex-grow", raw, d.Line);
                    break;

                case "padding":
                    if (TryEvaluateEdgeInsets(raw, in token, out var pad)) rb.Padding(pad);
                    else RecordValueDiag("padding", raw, d.Line);
                    break;

                case "margin":
                    if (TryEvaluateEdgeInsets(raw, in token, out var margin)) rb.Margin(margin);
                    else RecordValueDiag("margin", raw, d.Line);
                    break;

                case "border-radius":
                    if (TryEvaluateLength(raw, in token, out var radius)) rb.BorderRadius(radius);
                    else RecordValueDiag("border-radius", raw, d.Line);
                    break;

                case "font-size":
                    if (TryEvaluateLength(raw, in token, out var fontSize)) rb.FontSize(fontSize);
                    else RecordValueDiag("font-size", raw, d.Line);
                    break;

                case "font-weight":
                    if (TryEvaluateFontWeight(raw, in token, out var fontWeight)) rb.FontWeight(fontWeight);
                    else RecordValueDiag("font-weight", raw, d.Line);
                    break;

                case "line-height":
                    if (TryEvaluateFloat(raw, in token, out var lineHeight)) rb.LineHeight(lineHeight);
                    else RecordValueDiag("line-height", raw, d.Line);
                    break;

                case "opacity":
                    if (TryEvaluateFloat(raw, in token, out var opacity)) rb.Opacity(opacity);
                    else RecordValueDiag("opacity", raw, d.Line);
                    break;

                case "background":
                case "background-color":
                    if (TryEvaluateColor(raw, in token, out var bg)) rb.Background(bg);
                    else RecordValueDiag("background color", raw, d.Line);
                    break;

                case "border-color":
                    if (TryEvaluateColor(raw, in token, out var bc))
                    {
                        hasExplicitBorderColor = true;
                        explicitBorderColor = bc;
                        rb.BorderColor(bc);
                    }
                    else
                    {
                        RecordValueDiag("border-color", raw, d.Line);
                    }
                    break;

                case "border-width":
                    if (TryEvaluateLength(raw, in token, out var bw))
                    {
                        hasBorderWidth = true;
                        borderWidth = bw;
                    }
                    else
                    {
                        RecordValueDiag("border-width", raw, d.Line);
                    }
                    break;

                case "border":
                    if (TryParseBorderShorthand(raw, in token, out var shorthandWidth, out var shorthandColor))
                    {
                        hasBorderWidth = true;
                        borderWidth = shorthandWidth;
                        hasExplicitBorderColor = true;
                        explicitBorderColor = shorthandColor;
                    }
                    else
                    {
                        RecordValueDiag("border shorthand", raw, d.Line);
                    }
                    break;

                case "color":
                    if (TryEvaluateColor(raw, in token, out var fg)) rb.Color(fg);
                    else RecordValueDiag("color", raw, d.Line);
                    break;

                case "justify-content":
                    if (string.Equals(raw, "flex-start", StringComparison.OrdinalIgnoreCase) || string.Equals(raw, "start", StringComparison.OrdinalIgnoreCase))
                        rb.JustifyContent(0);
                    else if (string.Equals(raw, "center", StringComparison.OrdinalIgnoreCase)) rb.JustifyCenter();
                    else if (string.Equals(raw, "flex-end", StringComparison.OrdinalIgnoreCase) || string.Equals(raw, "end", StringComparison.OrdinalIgnoreCase))
                        rb.JustifyContent(2);
                    else if (string.Equals(raw, "space-between", StringComparison.OrdinalIgnoreCase)) rb.JustifyContent(3);
                    else if (string.Equals(raw, "space-around", StringComparison.OrdinalIgnoreCase)) rb.JustifyContent(4);
                    break;

                case "align-items":
                    if (string.Equals(raw, "stretch", StringComparison.OrdinalIgnoreCase)) rb.AlignItems(0);
                    else if (string.Equals(raw, "flex-start", StringComparison.OrdinalIgnoreCase) || string.Equals(raw, "start", StringComparison.OrdinalIgnoreCase))
                        rb.AlignItems(1);
                    else if (string.Equals(raw, "center", StringComparison.OrdinalIgnoreCase)) rb.AlignCenter();
                    else if (string.Equals(raw, "flex-end", StringComparison.OrdinalIgnoreCase) || string.Equals(raw, "end", StringComparison.OrdinalIgnoreCase))
                        rb.AlignItems(3);
                    break;
            }
        }

        if (hasBorderWidth)
        {
            if (hasExplicitBorderColor)
            {
                rb.Border(borderWidth, explicitBorderColor);
            }
            else
            {
                rb.BorderWidth(borderWidth);
            }
        }

        return noFatalTokenError;
    }

    private static bool TryEvaluateLength(string raw, in AliasToken token, out CssLength length)
    {
        var trimmed = raw.Trim();
        if (TryEvaluateFloat(trimmed, in token, out var px))
        {
            length = CssLength.Px(px);
            return true;
        }
        return CssLength.TryParse(trimmed, out length);
    }

    private static bool TryEvaluateEdgeInsets(string raw, in AliasToken token, out CssEdgeInsets insets)
    {
        var parts = SplitTopLevelWhitespace(raw.Trim());
        if (parts.Count == 1 && TryEvaluateLength(parts[0], in token, out var all))
        {
            insets = CssEdgeInsets.All(all);
            return true;
        }
        if (parts.Count == 2 &&
            TryEvaluateLength(parts[0], in token, out var v) &&
            TryEvaluateLength(parts[1], in token, out var h))
        {
            insets = CssEdgeInsets.Symmetric(v, h);
            return true;
        }
        if (parts.Count == 3 &&
            TryEvaluateLength(parts[0], in token, out var t3) &&
            TryEvaluateLength(parts[1], in token, out var h3) &&
            TryEvaluateLength(parts[2], in token, out var b3))
        {
            insets = new CssEdgeInsets(t3, h3, b3, h3);
            return true;
        }
        if (parts.Count == 4 &&
            TryEvaluateLength(parts[0], in token, out var t4) &&
            TryEvaluateLength(parts[1], in token, out var r4) &&
            TryEvaluateLength(parts[2], in token, out var b4) &&
            TryEvaluateLength(parts[3], in token, out var l4))
        {
            insets = new CssEdgeInsets(t4, r4, b4, l4);
            return true;
        }
        insets = default;
        return false;
    }

    private static bool TryParseBorderShorthand(string raw, in AliasToken token, out CssLength width, out ColorRgba color)
    {
        width = default;
        color = token.ColorBorder;
        var parts = SplitTopLevelWhitespace(raw);
        if (parts.Count < 2) return false;
        if (!TryEvaluateLength(parts[0], in token, out width)) return false;

        var colorPart = parts[^1];
        return TryEvaluateColor(colorPart, in token, out color);
    }

    private static List<string> SplitTopLevelWhitespace(string raw)
    {
        var result = new List<string>(4);
        var parenDepth = 0;
        var braceDepth = 0;
        var tokenStart = -1;

        for (var i = 0; i < raw.Length; i++)
        {
            var ch = raw[i];
            if (ch == '(') parenDepth++;
            else if (ch == ')' && parenDepth > 0) parenDepth--;
            else if (ch == '{') braceDepth++;
            else if (ch == '}' && braceDepth > 0) braceDepth--;

            var isWs = ch is ' ' or '\t' or '\r' or '\n';
            if (isWs && parenDepth == 0 && braceDepth == 0)
            {
                if (tokenStart >= 0)
                {
                    result.Add(raw.Substring(tokenStart, i - tokenStart));
                    tokenStart = -1;
                }
            }
            else if (tokenStart < 0)
            {
                tokenStart = i;
            }
        }

        if (tokenStart >= 0)
        {
            result.Add(raw.Substring(tokenStart));
        }

        return result;
    }

    private static bool TryEvaluateFontWeight(string raw, in AliasToken token, out int weight)
    {
        var trimmed = raw.Trim();
        if (string.Equals(trimmed, "normal", StringComparison.OrdinalIgnoreCase))
        {
            weight = 400;
            return true;
        }
        if (string.Equals(trimmed, "bold", StringComparison.OrdinalIgnoreCase))
        {
            weight = 700;
            return true;
        }

        if (TryEvaluateFloat(trimmed, in token, out var numeric) && numeric > 0f)
        {
            weight = (int)MathF.Round(numeric);
            return true;
        }

        weight = 400;
        return false;
    }

    /// <summary>Evaluates a float literal (with optional px suffix) or {token.*} expression without reflection.</summary>
    public static bool TryEvaluateFloat(string raw, in AliasToken token, out float value)
    {
        var trimmed = raw.Trim();
        if (trimmed.StartsWith('{') && trimmed.EndsWith('}'))
        {
            var expr = trimmed.Substring(1, trimmed.Length - 2).Trim();
            return TryResolveTokenFloat(expr, in token, out value);
        }

        if (trimmed.EndsWith("px", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed.Substring(0, trimmed.Length - 2).Trim();
        }

        return float.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>Evaluates a hex/rgb/rgba/hsl/hsla/named color literal, {token.*} expression, or LESS color expression without reflection.</summary>
    public static bool TryEvaluateColor(string raw, in AliasToken token, out ColorRgba color)
    {
        var trimmed = raw.Trim();
        if (trimmed.StartsWith('{') && trimmed.EndsWith('}'))
        {
            var expr = trimmed.Substring(1, trimmed.Length - 2).Trim();
            return TryEvaluateColorExpression(expr, in token, out color);
        }

        if (ColorRgba.TryParse(trimmed, out color))
        {
            return true;
        }

        if (trimmed.StartsWith('#'))
        {
            return TryParseHexColor(trimmed.AsSpan(), out color);
        }

        if (trimmed.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("rgba(", StringComparison.OrdinalIgnoreCase))
        {
            return TryParseRgbColor(trimmed, out color);
        }

        color = default;
        return false;
    }

    private static bool TryEvaluateColorExpression(string expr, in AliasToken token, out ColorRgba color)
    {
        expr = UnwrapOuterParens(expr.Trim());
        if (TryResolveTokenColor(expr, in token, out color))
        {
            return true;
        }

        // new ColorRgba(r, g, b, a) emitted by LESS compiler
        if ((expr.StartsWith("new ColorRgba(", StringComparison.Ordinal) ||
             expr.StartsWith("new global::WowUI.Style.ColorRgba(", StringComparison.Ordinal)) &&
            expr.EndsWith(')'))
        {
            var openParen = expr.IndexOf('(');
            var args = SplitTopLevelArgs(expr.Substring(openParen + 1, expr.Length - openParen - 2));
            if (args.Count is 3 or 4 &&
                byte.TryParse(args[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var cr) &&
                byte.TryParse(args[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var cg) &&
                byte.TryParse(args[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var cb))
            {
                byte ca = 255;
                if (args.Count == 3 || byte.TryParse(args[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out ca))
                {
                    color = new ColorRgba(cr, cg, cb, ca);
                    return true;
                }
            }
        }

        // ColorRgba.FromHex("#RRGGBB")
        if (expr.StartsWith("ColorRgba.FromHex(", StringComparison.Ordinal) && expr.EndsWith(')'))
        {
            var arg = expr.Substring("ColorRgba.FromHex(".Length, expr.Length - "ColorRgba.FromHex(".Length - 1).Trim().Trim('"');
            return TryParseHexColor(arg.AsSpan(), out color);
        }

        // ({colorCode}).WithAlpha({amtCode})
        const string withAlphaMarker = ").WithAlpha(";
        var waIdx = expr.LastIndexOf(withAlphaMarker, StringComparison.Ordinal);
        if (waIdx > 0 && expr.EndsWith(')'))
        {
            var innerColorExpr = expr.Substring(0, waIdx + 1);
            var alphaStr = expr.Substring(waIdx + withAlphaMarker.Length, expr.Length - (waIdx + withAlphaMarker.Length) - 1);
            if (TryEvaluateColorExpression(innerColorExpr, in token, out var baseCol) && TryParseCSharpFloatLiteral(alphaStr, out var alpha))
            {
                color = baseCol.WithAlpha(alpha);
                return true;
            }
        }

        // FastColor.Lighten(c, amt) / FastColor.Darken(c, amt)
        if (expr.StartsWith("FastColor.Lighten(", StringComparison.Ordinal) && expr.EndsWith(')'))
        {
            var args = SplitTopLevelArgs(expr.Substring("FastColor.Lighten(".Length, expr.Length - "FastColor.Lighten(".Length - 1));
            if (args.Count == 2 && TryEvaluateColorExpression(args[0], in token, out var c) && TryParseCSharpFloatLiteral(args[1], out var amt))
            {
                color = FastColor.Lighten(c, amt);
                return true;
            }
        }

        if (expr.StartsWith("FastColor.Darken(", StringComparison.Ordinal) && expr.EndsWith(')'))
        {
            var args = SplitTopLevelArgs(expr.Substring("FastColor.Darken(".Length, expr.Length - "FastColor.Darken(".Length - 1));
            if (args.Count == 2 && TryEvaluateColorExpression(args[0], in token, out var c) && TryParseCSharpFloatLiteral(args[1], out var amt))
            {
                color = FastColor.Darken(c, amt);
                return true;
            }
        }

        // FastColor.Mix(b, a, weight)
        if (expr.StartsWith("FastColor.Mix(", StringComparison.Ordinal) && expr.EndsWith(')'))
        {
            var args = SplitTopLevelArgs(expr.Substring("FastColor.Mix(".Length, expr.Length - "FastColor.Mix(".Length - 1));
            if (args.Count == 3
                && TryEvaluateColorExpression(args[0], in token, out var bCol)
                && TryEvaluateColorExpression(args[1], in token, out var aCol)
                && TryParseCSharpFloatLiteral(args[2], out var w))
            {
                color = FastColor.Mix(bCol, aCol, w);
                return true;
            }
        }

        if (expr.StartsWith('#'))
        {
            return TryParseHexColor(expr.AsSpan(), out color);
        }

        color = default;
        return false;
    }

    private static string UnwrapOuterParens(string s)
    {
        while (s.Length >= 2 && s[0] == '(' && s[^1] == ')')
        {
            var depth = 0;
            var wrapsAll = true;
            for (var i = 0; i < s.Length; i++)
            {
                if (s[i] == '(') depth++;
                else if (s[i] == ')')
                {
                    depth--;
                    if (depth == 0 && i < s.Length - 1)
                    {
                        wrapsAll = false;
                        break;
                    }
                }
            }
            if (!wrapsAll || depth != 0) break;
            s = s.Substring(1, s.Length - 2).Trim();
        }
        return s;
    }

    private static List<string> SplitTopLevelArgs(string raw)
    {
        var result = new List<string>(3);
        var depth = 0;
        var start = 0;
        for (var i = 0; i < raw.Length; i++)
        {
            var ch = raw[i];
            if (ch == '(') depth++;
            else if (ch == ')' && depth > 0) depth--;
            else if (ch == ',' && depth == 0)
            {
                result.Add(raw.Substring(start, i - start).Trim());
                start = i + 1;
            }
        }
        if (start <= raw.Length) result.Add(raw.Substring(start).Trim());
        return result;
    }

    private static bool TryParseCSharpFloatLiteral(string raw, out float value)
    {
        var s = raw.Trim();
        if (s.EndsWith('f') || s.EndsWith('F')) s = s[..^1].Trim();
        return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryResolveTokenFloat(string expr, in AliasToken token, out float value)
    {
        if (expr.StartsWith("token.Alias.", StringComparison.Ordinal))
        {
            expr = string.Concat("token.", expr.AsSpan("token.Alias.".Length));
        }
        switch (expr)
        {
            case "token.FontSize":
            case "token.Map.Seed.FontSize":
                value = token.FontSize;
                return true;
            case "token.FontSizeLG":
            case "token.Map.FontSizeLG":
                value = token.FontSizeLG;
                return true;
            case "token.FontSizeSM":
            case "token.Map.FontSizeSM":
                value = token.Map.FontSizeSM;
                return true;
            case "token.BorderRadius":
            case "token.Map.Seed.BorderRadius":
                value = token.BorderRadius;
                return true;
            case "token.BorderRadiusLG":
            case "token.Map.BorderRadiusLG":
                value = token.BorderRadiusLG;
                return true;
            case "token.BorderRadiusSM":
            case "token.Map.BorderRadiusSM":
                value = token.Map.BorderRadiusSM;
                return true;
            case "token.ControlHeight":
            case "token.Map.Seed.ControlHeight":
                value = token.ControlHeight;
                return true;
            case "token.ControlHeightSM":
            case "token.Map.ControlHeightSM":
                value = token.Map.ControlHeightSM;
                return true;
            case "token.ControlHeightLG":
            case "token.Map.ControlHeightLG":
                value = token.Map.ControlHeightLG;
                return true;
            case "token.PaddingXS":
            case "token.Map.PaddingXS":
                value = token.Map.PaddingXS;
                return true;
            case "token.PaddingSM":
            case "token.Map.PaddingSM":
                value = token.PaddingSM;
                return true;
            case "token.PaddingMD":
            case "token.Map.PaddingMD":
                value = token.PaddingMD;
                return true;
            case "token.PaddingLG":
            case "token.Map.PaddingLG":
                value = token.Map.PaddingLG;
                return true;
            case "token.PaddingContentHorizontal":
                value = token.PaddingContentHorizontal;
                return true;
            case "token.PaddingContentVertical":
                value = token.PaddingContentVertical;
                return true;
            case "token.MarginXXS":
            case "token.Map.MarginXXS":
                value = token.MarginXXS;
                return true;
            case "token.MarginSM":
            case "token.Map.MarginSM":
                value = token.MarginSM;
                return true;
            case "token.MarginMD":
            case "token.Map.MarginMD":
                value = token.Map.MarginMD;
                return true;
            case "token.MotionDurationFastMs":
            case "token.Map.MotionDurationFastMs":
                value = token.MotionDurationFastMs;
                return true;
            case "token.MotionDurationMidMs":
            case "token.Map.MotionDurationMidMs":
                value = token.MotionDurationMidMs;
                return true;
            case "token.MotionDurationSlowMs":
            case "token.Map.MotionDurationSlowMs":
                value = token.Map.MotionDurationSlowMs;
                return true;
            case "token.FontWeightStrong":
                value = token.FontWeightStrong;
                return true;
            default:
                value = 0f;
                return false;
        }
    }

    private static bool TryResolveTokenColor(string expr, in AliasToken token, out ColorRgba color)
    {
        if (expr.StartsWith("token.Alias.", StringComparison.Ordinal))
        {
            expr = string.Concat("token.", expr.AsSpan("token.Alias.".Length));
        }
        switch (expr)
        {
            case "token.ColorPrimary":
            case "token.Map.Seed.ColorPrimary":
                color = token.ColorPrimary;
                return true;
            case "token.ColorPrimaryBg":
            case "token.Map.ColorPrimaryBg":
                color = token.ColorPrimaryBg;
                return true;
            case "token.ColorPrimaryHover":
            case "token.Map.ColorPrimaryHover":
                color = token.ColorPrimaryHover;
                return true;
            case "token.ColorPrimaryActive":
            case "token.Map.ColorPrimaryActive":
                color = token.ColorPrimaryActive;
                return true;
            case "token.ColorBgContainer":
            case "token.Map.ColorBgContainer":
                color = token.ColorBgContainer;
                return true;
            case "token.ColorBgElevated":
            case "token.Map.ColorBgElevated":
                color = token.ColorBgElevated;
                return true;
            case "token.ColorBgLayout":
            case "token.Map.ColorBgLayout":
                color = token.ColorBgLayout;
                return true;
            case "token.ColorBgContainerDisabled":
            case "token.Map.ColorBgContainerDisabled":
                color = token.ColorBgContainerDisabled;
                return true;
            case "token.ColorText":
            case "token.Map.ColorText":
                color = token.ColorText;
                return true;
            case "token.ColorTextSecondary":
            case "token.Map.ColorTextSecondary":
                color = token.ColorTextSecondary;
                return true;
            case "token.ColorTextDisabled":
            case "token.Map.ColorTextDisabled":
                color = token.ColorTextDisabled;
                return true;
            case "token.ColorBorder":
            case "token.Map.ColorBorder":
                color = token.ColorBorder;
                return true;
            case "token.ColorBorderSecondary":
            case "token.Map.ColorBorderSecondary":
                color = token.ColorBorderSecondary;
                return true;
            case "token.ColorLink":
                color = token.ColorLink;
                return true;
            case "token.ColorLinkHover":
                color = token.ColorLinkHover;
                return true;
            case "token.ControlOutline":
                color = token.ControlOutline;
                return true;
            case "token.ColorSuccess":
            case "token.Map.Seed.ColorSuccess":
                color = token.Map.Seed.ColorSuccess;
                return true;
            case "token.ColorWarning":
            case "token.Map.Seed.ColorWarning":
                color = token.Map.Seed.ColorWarning;
                return true;
            case "token.ColorError":
            case "token.Map.Seed.ColorError":
                color = token.Map.Seed.ColorError;
                return true;
            case "token.ColorBgBase":
            case "token.Map.Seed.ColorBgBase":
                color = token.Map.Seed.ColorBgBase;
                return true;
            case "token.ColorTextBase":
            case "token.Map.Seed.ColorTextBase":
                color = token.Map.Seed.ColorTextBase;
                return true;
            default:
                color = default;
                return false;
        }
    }

    private static bool TryParseHexColor(ReadOnlySpan<char> hex, out ColorRgba color)
    {
        color = default;
        if (hex.StartsWith("#")) hex = hex[1..];

        if (hex.Length == 3)
        {
            if (TryParseHexNibble(hex[0], out var r) &&
                TryParseHexNibble(hex[1], out var g) &&
                TryParseHexNibble(hex[2], out var b))
            {
                color = new ColorRgba((byte)((r << 4) | r), (byte)((g << 4) | g), (byte)((b << 4) | b), 255);
                return true;
            }
            return false;
        }

        if (hex.Length == 6)
        {
            if (byte.TryParse(hex[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r) &&
                byte.TryParse(hex[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g) &&
                byte.TryParse(hex[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
            {
                color = new ColorRgba(r, g, b, 255);
                return true;
            }
            return false;
        }

        if (hex.Length == 8)
        {
            if (byte.TryParse(hex[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r) &&
                byte.TryParse(hex[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g) &&
                byte.TryParse(hex[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b) &&
                byte.TryParse(hex[6..8], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var a))
            {
                color = new ColorRgba(r, g, b, a);
                return true;
            }
            return false;
        }

        return false;
    }

    private static bool TryParseHexNibble(char ch, out byte nibble)
    {
        if (ch >= '0' && ch <= '9') { nibble = (byte)(ch - '0'); return true; }
        if (ch >= 'a' && ch <= 'f') { nibble = (byte)(ch - 'a' + 10); return true; }
        if (ch >= 'A' && ch <= 'F') { nibble = (byte)(ch - 'A' + 10); return true; }
        nibble = 0;
        return false;
    }

    private static bool TryParseRgbColor(string raw, out ColorRgba color)
    {
        color = default;
        var open = raw.IndexOf('(');
        var close = raw.LastIndexOf(')');
        if (open < 0 || close <= open) return false;

        var inner = raw.Substring(open + 1, close - open - 1);
        var parts = inner.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 3 or > 4) return false;

        if (!byte.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var r) ||
            !byte.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var g) ||
            !byte.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var b))
        {
            return false;
        }

        byte a = 255;
        if (parts.Length == 4)
        {
            if (!float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var af))
            {
                return false;
            }
            a = af <= 1f ? (byte)Math.Clamp(MathF.Round(af * 255f), 0f, 255f) : (byte)Math.Clamp(MathF.Round(af), 0f, 255f);
        }

        color = new ColorRgba(r, g, b, a);
        return true;
    }

    private static double ElapsedMs(long start, long end)
        => (end - start) * 1000.0 / Stopwatch.Frequency;
}
