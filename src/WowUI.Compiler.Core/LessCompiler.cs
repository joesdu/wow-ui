using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace WowUI.Compiler.Core;

/// <summary>
/// Zero-reflection compile-time LESS preprocessor and CSS rule compiler shared by <c>WowUI.Compiler</c>
/// (<c>netstandard2.0</c>), <c>WowUI.LanguageServer</c>, and <c>WowUI.HotReload</c> (<c>net11.0</c>).
/// Supports single-line/block comments, lexically scoped variables &amp; interpolation (<c>@var</c> / <c>@{var}</c>),
/// arbitrary <c>&amp;</c> nesting with Cartesian selector expansion, unit-preserving compile-time arithmetic,
/// parameterless/parameterized mixins with default arguments &amp; cycle protection, and LESS color functions
/// (<c>lighten</c>, <c>darken</c>, <c>fade</c>, <c>mix</c>) with both compile-time folding and dynamic <c>{token.*}</c> lowering.
/// </summary>
public static class LessCompiler
{
    private const int MaxMixinDepth = 32;
    private const int MaxVariableDepth = 32;

    /// <summary>
    /// Compiles a standalone LESS stylesheet string into flat <see cref="WowCssRule"/> instances and positioned diagnostics.
    /// </summary>
    public static List<WowCssRule> Compile(string lessSource, List<WowDiagnostic> diagnostics)
    {
        lessSource ??= string.Empty;
        var lineMap = new SourceLineMap(lessSource);
        var rules = new List<WowCssRule>();
        Compile(lessSource, lessSource, 0, isLess: true, lineMap, rules, diagnostics);
        return rules;
    }

    internal static void Compile(
        string fullSource,
        string styleContent,
        int styleStartOffset,
        bool isLess,
        SourceLineMap lineMap,
        List<WowCssRule> outputRules,
        List<WowDiagnostic> diagnostics,
        string? sourceFilePath = null,
        int styleSourceOrder = 0)
    {
        var pos = 0;
        var rootBlock = ParseBlock(
            fullSource,
            styleContent,
            styleStartOffset,
            ref pos,
            isLess,
            isRoot: true,
            lineMap,
            diagnostics);

        var rootScope = new LessScope(parent: null);
        var ctx = new EvalContext(fullSource, lineMap, diagnostics, isLess, sourceFilePath, styleSourceOrder);
        EvaluateBlock(
            rootBlock,
            rootScope,
            parentSelector: string.Empty,
            parentSelectorSpan: WowSourceSpan.Empty,
            targetRule: null,
            outputRules,
            ctx);
    }

    // =========================================================================
    // 1. Intermediate LESS / CSS AST
    // =========================================================================

    private abstract class LessStatement
    {
        public WowSourceSpan Span { get; }
        protected LessStatement(WowSourceSpan span) => Span = span;
    }

    private sealed class LessBlock
    {
        public List<LessStatement> Statements { get; } = new List<LessStatement>();
    }

    private sealed class LessVarDecl : LessStatement
    {
        public string Name { get; }
        public string RawValue { get; }
        public WowSourceSpan ValueSpan { get; }

        public LessVarDecl(string name, string rawValue, WowSourceSpan valueSpan, WowSourceSpan fullSpan)
            : base(fullSpan)
        {
            Name = name;
            RawValue = rawValue;
            ValueSpan = valueSpan;
        }
    }

    private sealed class LessMixinParam
    {
        public string Name { get; }
        public string? DefaultRawValue { get; }
        public WowSourceSpan DefaultValueSpan { get; }

        public LessMixinParam(string name, string? defaultRawValue, WowSourceSpan defaultValueSpan)
        {
            Name = name;
            DefaultRawValue = defaultRawValue;
            DefaultValueSpan = defaultValueSpan;
        }
    }

    private sealed class LessMixinDef : LessStatement
    {
        public string Name { get; }
        public List<LessMixinParam> Parameters { get; }
        public LessBlock Body { get; }
        public bool IsParametric { get; }

        public LessMixinDef(string name, List<LessMixinParam> parameters, LessBlock body, bool isParametric, WowSourceSpan span)
            : base(span)
        {
            Name = name;
            Parameters = parameters;
            Body = body;
            IsParametric = isParametric;
        }
    }

    private sealed class LessMixinArg
    {
        public string? NamedParam { get; }
        public string RawValue { get; }
        public WowSourceSpan ValueSpan { get; }

        public LessMixinArg(string? namedParam, string rawValue, WowSourceSpan valueSpan)
        {
            NamedParam = namedParam;
            RawValue = rawValue;
            ValueSpan = valueSpan;
        }
    }

    private sealed class LessMixinCall : LessStatement
    {
        public string Name { get; }
        public List<LessMixinArg> Arguments { get; }
        public bool HasParens { get; }

        public LessMixinCall(string name, List<LessMixinArg> arguments, bool hasParens, WowSourceSpan span)
            : base(span)
        {
            Name = name;
            Arguments = arguments;
            HasParens = hasParens;
        }
    }

    private sealed class LessRuleNode : LessStatement
    {
        public string RawSelector { get; }
        public WowSourceSpan SelectorSpan { get; }
        public LessBlock Body { get; }

        public LessRuleNode(string rawSelector, WowSourceSpan selectorSpan, LessBlock body)
            : base(selectorSpan)
        {
            RawSelector = rawSelector;
            SelectorSpan = selectorSpan;
            Body = body;
        }
    }

    private sealed class LessDeclNode : LessStatement
    {
        public string RawProperty { get; }
        public string RawValue { get; }
        public WowSourceSpan PropertySpan { get; }
        public WowSourceSpan ValueSpan { get; }
        public WowSourceSpan UnwrappedTokenSpan { get; }

        public LessDeclNode(
            string rawProperty,
            string rawValue,
            WowSourceSpan propertySpan,
            WowSourceSpan valueSpan,
            WowSourceSpan unwrappedTokenSpan,
            WowSourceSpan fullSpan)
            : base(fullSpan)
        {
            RawProperty = rawProperty;
            RawValue = rawValue;
            PropertySpan = propertySpan;
            ValueSpan = valueSpan;
            UnwrappedTokenSpan = unwrappedTokenSpan;
        }
    }

    // =========================================================================
    // 2. Recursive-Descent LESS / CSS Block Parser
    // =========================================================================

    private static LessBlock ParseBlock(
        string fullSource,
        string css,
        int styleStartOffset,
        ref int pos,
        bool isLess,
        bool isRoot,
        SourceLineMap lineMap,
        List<WowDiagnostic> diagnostics)
    {
        var block = new LessBlock();
        var len = css.Length;

        while (pos < len)
        {
            SkipWhitespaceAndComments(css, styleStartOffset, ref pos, isLess, lineMap, diagnostics);
            if (pos >= len) break;

            if (css[pos] == '}')
            {
                if (!isRoot)
                {
                    pos++;
                    return block;
                }

                diagnostics.Add(new WowDiagnostic(
                    "WOW015",
                    "Unexpected '}' in stylesheet.",
                    WowDiagnosticSeverity.Error,
                    lineMap.GetSpan(styleStartOffset + pos, 1)));
                pos++;
                continue;
            }

            if (css[pos] == ';')
            {
                pos++;
                continue;
            }

            var start = pos;
            var braceDepth = 0;
            var parenDepth = 0;
            var bracketDepth = 0;
            var quote = '\0';
            var closedStatement = false;

            while (pos < len)
            {
                var c = css[pos];

                if (quote != '\0')
                {
                    if (c == '\\' && pos + 1 < len) { pos += 2; continue; }
                    if (c == quote) quote = '\0';
                    pos++;
                    continue;
                }

                // Comments inside selectors or values
                if (c == '/' && pos + 1 < len && css[pos + 1] == '*')
                {
                    var end = css.IndexOf("*/", pos + 2, StringComparison.Ordinal);
                    if (end < 0)
                    {
                        diagnostics.Add(new WowDiagnostic(
                            "WOW004",
                            "Unterminated block comment '/*' in stylesheet.",
                            WowDiagnosticSeverity.Error,
                            lineMap.GetSpan(styleStartOffset + pos, Math.Min(2, len - pos))));
                        pos = len;
                        break;
                    }
                    pos = end + 2;
                    continue;
                }

                if (isLess && c == '/' && pos + 1 < len && css[pos + 1] == '/' && parenDepth == 0)
                {
                    // Treat '//' as a LESS line comment outside strings and parens (e.g. preserves url(http://...))
                    while (pos < len && css[pos] != '\r' && css[pos] != '\n') pos++;
                    continue;
                }

                if (c == '"' || c == '\'')
                {
                    quote = c;
                    pos++;
                    continue;
                }

                if (c == '(') { parenDepth++; pos++; continue; }
                if (c == ')' && parenDepth > 0) { parenDepth--; pos++; continue; }
                if (c == '[') { bracketDepth++; pos++; continue; }
                if (c == ']' && bracketDepth > 0) { bracketDepth--; pos++; continue; }

                // LESS @{var} interpolation is NOT a rule block opener
                if (isLess && c == '@' && pos + 1 < len && css[pos + 1] == '{')
                {
                    var closeInterp = css.IndexOf('}', pos + 2);
                    if (closeInterp >= 0)
                    {
                        pos = closeInterp + 1;
                        continue;
                    }
                }

                if (c == '{' && braceDepth == 0 && parenDepth == 0)
                {
                    var prefixRaw = css.Substring(start, pos - start);
                    var prefix = StripCommentsForScan(prefixRaw, isLess).Trim();

                    // Check if this '{' starts a C# {token.*} expression inside a declaration or @var
                    if (IsTokenExpressionBrace(prefix, isLess, isRoot))
                    {
                        braceDepth++;
                        pos++;
                        continue;
                    }

                    // Otherwise it's a nested rule or mixin definition!
                    var headerSpan = lineMap.GetTrimmedSpan(fullSource, styleStartOffset + start, pos - start);
                    pos++; // consume '{'
                    var childBody = ParseBlock(fullSource, css, styleStartOffset, ref pos, isLess, isRoot: false, lineMap, diagnostics);

                    if (isLess && TryParseMixinDefinitionHeader(prefix, headerSpan, fullSource, styleStartOffset + start, lineMap, diagnostics, out var mixinName, out var mixinParams))
                    {
                        block.Statements.Add(new LessMixinDef(mixinName, mixinParams, childBody, isParametric: true, headerSpan));
                    }
                    else
                    {
                        block.Statements.Add(new LessRuleNode(prefix, headerSpan, childBody));
                    }

                    closedStatement = true;
                    break;
                }

                if (c == '{')
                {
                    braceDepth++;
                    pos++;
                    continue;
                }

                if (c == '}' && braceDepth > 0)
                {
                    braceDepth--;
                    pos++;
                    continue;
                }

                if ((c == ';' || c == '}') && braceDepth == 0 && parenDepth == 0 && bracketDepth == 0)
                {
                    var stmtLen = pos - start;
                    var stmtSpan = lineMap.GetTrimmedSpan(fullSource, styleStartOffset + start, stmtLen);
                    var stmtText = StripCommentsForScan(css.Substring(start, stmtLen), isLess).Trim();
                    if (c == ';') pos++;

                    if (stmtText.Length > 0)
                    {
                        AddSimpleStatement(
                            block,
                            fullSource,
                            styleStartOffset + start,
                            stmtLen,
                            stmtText,
                            stmtSpan,
                            isLess,
                            isRoot,
                            lineMap,
                            diagnostics);
                    }

                    closedStatement = true;
                    break;
                }

                pos++;
            }

            if (!closedStatement && pos > start)
            {
                var stmtLen = pos - start;
                var stmtSpan = lineMap.GetTrimmedSpan(fullSource, styleStartOffset + start, stmtLen);
                var stmtText = StripCommentsForScan(css.Substring(start, stmtLen), isLess).Trim();
                if (stmtText.Length > 0)
                {
                    AddSimpleStatement(
                        block,
                        fullSource,
                        styleStartOffset + start,
                        stmtLen,
                        stmtText,
                        stmtSpan,
                        isLess,
                        isRoot,
                        lineMap,
                        diagnostics);
                }
            }
        }

        if (!isRoot)
        {
            var eofOffset = Math.Min(fullSource.Length, styleStartOffset + css.Length);
            diagnostics.Add(new WowDiagnostic(
                "WOW004",
                "Unclosed '{' block in <style> section; expected '}'.",
                WowDiagnosticSeverity.Error,
                lineMap.GetSpan(Math.Max(styleStartOffset, eofOffset - 1), eofOffset > styleStartOffset ? 1 : 0)));
        }

        return block;
    }

    private static void AddSimpleStatement(
        LessBlock block,
        string fullSource,
        int stmtAbsStart,
        int stmtRawLen,
        string stmtText,
        WowSourceSpan stmtSpan,
        bool isLess,
        bool isRoot,
        SourceLineMap lineMap,
        List<WowDiagnostic> diagnostics)
    {
        // 0. Reject recursive CSS/LESS @import inside stylesheets (WOW025)
        if (IsCssImportAtRule(stmtText))
        {
            diagnostics.Add(new WowDiagnostic(
                "WOW025",
                "Recursive '@import' inside CSS/LESS stylesheets is not supported. Import external stylesheets at the top level of the '.wowui' component instead.",
                WowDiagnosticSeverity.Error,
                stmtSpan));
            return;
        }

        // 1. LESS variable declaration: @name: value;
        if (isLess && stmtText[0] == '@' && !stmtText.StartsWith("@{", StringComparison.Ordinal))
        {
            var colon = FindTopLevelColon(stmtText);
            if (colon > 1)
            {
                var varName = stmtText.Substring(1, colon - 1).Trim();
                if (IsValidLessIdent(varName))
                {
                    var valText = stmtText.Substring(colon + 1).Trim();
                    var valSpan = ComputeValueSpanAfterColon(fullSource, stmtAbsStart, stmtRawLen, stmtSpan, lineMap, unwrapBraces: false);
                    if (valText.Length == 0)
                    {
                        diagnostics.Add(new WowDiagnostic(
                            "WOW015",
                            $"Empty value for LESS variable '@{varName}'.",
                            WowDiagnosticSeverity.Error,
                            stmtSpan));
                    }
                    else
                    {
                        block.Statements.Add(new LessVarDecl(varName, valText, valSpan, stmtSpan));
                    }
                    return;
                }
            }

            diagnostics.Add(new WowDiagnostic(
                "WOW015",
                $"Invalid LESS variable declaration '{stmtText}'.",
                WowDiagnosticSeverity.Error,
                stmtSpan));
            return;
        }

        // 2. LESS mixin call: .mixin(args); or .mixin(); or .mixin;
        if (isLess && stmtText[0] == '.' && TryParseMixinCall(stmtText, stmtSpan, lineMap, diagnostics, out var call))
        {
            block.Statements.Add(call!);
            return;
        }

        // 3. Property declaration: property: value;
        var declColon = FindTopLevelColon(stmtText);
        if (declColon > 0 && !isRoot)
        {
            var prop = stmtText.Substring(0, declColon).Trim();
            var val = stmtText.Substring(declColon + 1).Trim();
            var propSpan = lineMap.GetSpan(stmtSpan.StartOffset, Math.Min(prop.Length, stmtSpan.Length));
            var valSpan = ComputeValueSpanAfterColon(fullSource, stmtAbsStart, stmtRawLen, stmtSpan, lineMap, unwrapBraces: false);
            var unwrappedSpan = ComputeValueSpanAfterColon(fullSource, stmtAbsStart, stmtRawLen, stmtSpan, lineMap, unwrapBraces: true);

            block.Statements.Add(new LessDeclNode(prop, val, propSpan, valSpan, unwrappedSpan, stmtSpan));
            return;
        }

        if (!isRoot)
        {
            diagnostics.Add(new WowDiagnostic(
                "WOW008",
                $"Invalid CSS declaration '{stmtText}'.",
                WowDiagnosticSeverity.Warning,
                stmtSpan));
        }
        else
        {
            diagnostics.Add(new WowDiagnostic(
                "WOW008",
                $"Unexpected top-level statement '{stmtText}' in <style>.",
                WowDiagnosticSeverity.Warning,
                stmtSpan));
        }
    }

    private static WowSourceSpan ComputeValueSpanAfterColon(
        string fullSource,
        int stmtAbsStart,
        int stmtRawLen,
        WowSourceSpan fallbackSpan,
        SourceLineMap lineMap,
        bool unwrapBraces)
    {
        var limit = Math.Min(fullSource.Length, stmtAbsStart + stmtRawLen);
        var colonPos = -1;
        var quote = '\0';
        var parenDepth = 0;
        for (var i = stmtAbsStart; i < limit; i++)
        {
            var c = fullSource[i];
            if (quote != '\0')
            {
                if (c == '\\' && i + 1 < limit) { i++; continue; }
                if (c == quote) quote = '\0';
                continue;
            }
            if (c == '"' || c == '\'') quote = c;
            else if (c == '(') parenDepth++;
            else if (c == ')' && parenDepth > 0) parenDepth--;
            else if (c == ':' && parenDepth == 0)
            {
                colonPos = i;
                break;
            }
        }

        if (colonPos < 0) return fallbackSpan;
        var valAbsStart = colonPos + 1;
        var valRawLen = limit - valAbsStart;
        return unwrapBraces
            ? lineMap.GetUnwrappedBraceExpressionSpan(fullSource, valAbsStart, valRawLen)
            : lineMap.GetTrimmedSpan(fullSource, valAbsStart, valRawLen);
    }

    private static bool IsTokenExpressionBrace(string prefix, bool isLess, bool isRoot)
    {
        if (prefix.Length == 0) return false;

        // Top-level or scoped LESS variable with C# token expression: @radius: {token.BorderRadius};
        if (isLess && prefix[0] == '@' && !prefix.StartsWith("@{", StringComparison.Ordinal))
        {
            var varColon = FindTopLevelColon(prefix);
            if (varColon > 1 && IsValidLessIdent(prefix.Substring(1, varColon - 1).Trim()))
            {
                return true;
            }
        }

        if (isRoot) return false;

        var colonIdx = prefix.IndexOf(':');
        if (colonIdx <= 0) return false;

        // Property name before ':' must be pure identifier (or @{var} interpolation), never selector chars (., &, >, [, space)
        var i = 0;
        while (i < colonIdx)
        {
            var ch = prefix[i];
            if (isLess && ch == '@' && i + 1 < colonIdx && prefix[i + 1] == '{')
            {
                var close = prefix.IndexOf('}', i + 2);
                if (close < 0 || close >= colonIdx) return false;
                i = close + 1;
                continue;
            }
            if (!IsPropertyNameChar(ch)) return false;
            i++;
        }

        // 'color:{token.X}', 'color: {token.X}', 'padding: 8px {token.X}', 'padding:8px {token.X}', 'margin:-4px {token.X}', 'border:solid {token.X}' -> declaration!
        // 'button:hover' / 'div::before' -> starts with letter or ':' immediately after ':' -> selector!
        if (colonIdx == prefix.Length - 1) return true;
        var afterColon = prefix[colonIdx + 1];
        if (char.IsWhiteSpace(afterColon)) return true;
        if (afterColon == ':') return false;
        if (!IsAsciiLetter(afterColon)) return true;

        // Disambiguate 'border:solid {token.X}' (known CSS property) from 'button:hover { ... }' (tag + pseudo-class)
        var propName = prefix.Substring(0, colonIdx).Trim();
        return IsKnownCssPropertyName(propName);
    }

    private static bool IsCssImportAtRule(string stmtText)
    {
        if (stmtText.Length < 7 || !stmtText.StartsWith("@import", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (stmtText.Length == 7)
        {
            return true;
        }

        var next = stmtText[7];
        return char.IsWhiteSpace(next) || next == '"' || next == '\'' || next == '(';
    }

    private static bool IsKnownCssPropertyName(string propName)
    {
        var all = CssPropertyCatalog.AllSupportedPropertyNames;
        for (var i = 0; i < all.Count; i++)
        {
            if (string.Equals(all[i], propName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static bool TryParseMixinDefinitionHeader(
        string header,
        WowSourceSpan headerSpan,
        string fullSource,
        int headerAbsStart,
        SourceLineMap lineMap,
        List<WowDiagnostic> diagnostics,
        out string mixinName,
        out List<LessMixinParam> parameters)
    {
        mixinName = string.Empty;
        parameters = new List<LessMixinParam>();

        if (header.Length < 4 || header[0] != '.') return false;

        var openParen = header.IndexOf('(');
        if (openParen <= 1 || header[header.Length - 1] != ')') return false;

        var name = header.Substring(1, openParen - 1).Trim();
        if (!IsValidLessIdent(name)) return false;

        // Ensure openParen matches the final ')' at the end of header (no trailing selector after ')')
        var depth = 0;
        var quote = '\0';
        for (var i = openParen; i < header.Length; i++)
        {
            var c = header[i];
            if (quote != '\0')
            {
                if (c == '\\' && i + 1 < header.Length) { i++; continue; }
                if (c == quote) quote = '\0';
                continue;
            }
            if (c == '"' || c == '\'') quote = c;
            else if (c == '(') depth++;
            else if (c == ')')
            {
                depth--;
                if (depth == 0 && i != header.Length - 1) return false;
            }
        }
        if (depth != 0) return false;

        mixinName = name;
        var inner = header.Substring(openParen + 1, header.Length - openParen - 2).Trim();
        if (inner.Length == 0) return true;

        var parts = SplitMixinList(inner);
        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts[i].Trim();
            if (part.Length == 0) continue;

            if (part[0] != '@')
            {
                diagnostics.Add(new WowDiagnostic(
                    "WOW013",
                    $"Invalid parameter '{part}' in LESS mixin '.{name}(...)'. Expected '@param' or '@param: default'.",
                    WowDiagnosticSeverity.Error,
                    headerSpan));
                continue;
            }

            var colon = FindTopLevelColon(part);
            if (colon > 1)
            {
                var pName = part.Substring(1, colon - 1).Trim();
                var defVal = part.Substring(colon + 1).Trim();
                if (!IsValidLessIdent(pName))
                {
                    diagnostics.Add(new WowDiagnostic(
                        "WOW013",
                        $"Invalid parameter name '@{pName}' in LESS mixin '.{name}(...)'.",
                        WowDiagnosticSeverity.Error,
                        headerSpan));
                    continue;
                }
                parameters.Add(new LessMixinParam(pName, defVal, headerSpan));
            }
            else
            {
                var pName = part.Substring(1).Trim();
                if (!IsValidLessIdent(pName))
                {
                    diagnostics.Add(new WowDiagnostic(
                        "WOW013",
                        $"Invalid parameter name '@{pName}' in LESS mixin '.{name}(...)'.",
                        WowDiagnosticSeverity.Error,
                        headerSpan));
                    continue;
                }
                parameters.Add(new LessMixinParam(pName, null, headerSpan));
            }
        }

        _ = fullSource;
        _ = headerAbsStart;
        _ = lineMap;
        return true;
    }

    private static bool TryParseMixinCall(
        string stmt,
        WowSourceSpan stmtSpan,
        SourceLineMap lineMap,
        List<WowDiagnostic> diagnostics,
        out LessMixinCall? call)
    {
        call = null;
        if (stmt.Length < 2 || stmt[0] != '.') return false;

        var openParen = stmt.IndexOf('(');
        if (openParen < 0)
        {
            // Parameterless mixin call without parens: .flex-center;
            var bareName = stmt.Substring(1).Trim();
            if (!IsValidLessIdent(bareName)) return false;
            call = new LessMixinCall(bareName, new List<LessMixinArg>(), hasParens: false, stmtSpan);
            return true;
        }

        if (stmt[stmt.Length - 1] != ')') return false;
        var name = stmt.Substring(1, openParen - 1).Trim();
        if (!IsValidLessIdent(name)) return false;

        // Verify balanced parens closing at the end
        var depth = 0;
        var quote = '\0';
        for (var i = openParen; i < stmt.Length; i++)
        {
            var c = stmt[i];
            if (quote != '\0')
            {
                if (c == '\\' && i + 1 < stmt.Length) { i++; continue; }
                if (c == quote) quote = '\0';
                continue;
            }
            if (c == '"' || c == '\'') quote = c;
            else if (c == '(') depth++;
            else if (c == ')')
            {
                depth--;
                if (depth == 0 && i != stmt.Length - 1) return false;
            }
        }
        if (depth != 0)
        {
            diagnostics.Add(new WowDiagnostic(
                "WOW013",
                $"Unclosed argument list in LESS mixin call '{stmt}'.",
                WowDiagnosticSeverity.Error,
                stmtSpan));
            return false;
        }

        var args = new List<LessMixinArg>();
        var inner = stmt.Substring(openParen + 1, stmt.Length - openParen - 2).Trim();
        if (inner.Length > 0)
        {
            var parts = SplitMixinList(inner);
            for (var i = 0; i < parts.Count; i++)
            {
                var part = parts[i].Trim();
                if (part.Length == 0) continue;

                // Named argument: @param: value
                if (part[0] == '@' && !part.StartsWith("@{", StringComparison.Ordinal))
                {
                    var colon = FindTopLevelColon(part);
                    if (colon > 1)
                    {
                        var pName = part.Substring(1, colon - 1).Trim();
                        if (IsValidLessIdent(pName))
                        {
                            var val = part.Substring(colon + 1).Trim();
                            args.Add(new LessMixinArg(pName, val, stmtSpan));
                            continue;
                        }
                    }
                }

                args.Add(new LessMixinArg(null, part, stmtSpan));
            }
        }

        _ = lineMap;
        call = new LessMixinCall(name, args, hasParens: true, stmtSpan);
        return true;
    }

    private static List<string> SplitMixinList(string inner)
    {
        // Standard LESS: if top-level ';' exists, split on ';', else split on ','
        var hasTopLevelSemicolon = ContainsTopLevelChar(inner, ';');
        var sep = hasTopLevelSemicolon ? ';' : ',';
        return SplitTopLevelChar(inner, sep);
    }

    private static bool ContainsTopLevelChar(string s, char target)
    {
        var paren = 0;
        var brace = 0;
        var bracket = 0;
        var quote = '\0';
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (quote != '\0')
            {
                if (c == '\\' && i + 1 < s.Length) { i++; continue; }
                if (c == quote) quote = '\0';
                continue;
            }
            if (c == '"' || c == '\'') quote = c;
            else if (c == '(') paren++;
            else if (c == ')' && paren > 0) paren--;
            else if (c == '{') brace++;
            else if (c == '}' && brace > 0) brace--;
            else if (c == '[') bracket++;
            else if (c == ']' && bracket > 0) bracket--;
            else if (c == target && paren == 0 && brace == 0 && bracket == 0) return true;
        }
        return false;
    }

    private static List<string> SplitTopLevelChar(string s, char sep)
    {
        var result = new List<string>();
        var paren = 0;
        var brace = 0;
        var bracket = 0;
        var quote = '\0';
        var start = 0;
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (quote != '\0')
            {
                if (c == '\\' && i + 1 < s.Length) { i++; continue; }
                if (c == quote) quote = '\0';
                continue;
            }
            if (c == '"' || c == '\'') quote = c;
            else if (c == '(') paren++;
            else if (c == ')' && paren > 0) paren--;
            else if (c == '{') brace++;
            else if (c == '}' && brace > 0) brace--;
            else if (c == '[') bracket++;
            else if (c == ']' && bracket > 0) bracket--;
            else if (c == sep && paren == 0 && brace == 0 && bracket == 0)
            {
                result.Add(s.Substring(start, i - start));
                start = i + 1;
            }
        }
        result.Add(s.Substring(start));
        return result;
    }

    private static int FindTopLevelColon(string s)
    {
        var paren = 0;
        var brace = 0;
        var bracket = 0;
        var quote = '\0';
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (quote != '\0')
            {
                if (c == '\\' && i + 1 < s.Length) { i++; continue; }
                if (c == quote) quote = '\0';
                continue;
            }
            if (c == '"' || c == '\'') quote = c;
            else if (c == '(') paren++;
            else if (c == ')' && paren > 0) paren--;
            else if (c == '{') brace++;
            else if (c == '}' && brace > 0) brace--;
            else if (c == '[') bracket++;
            else if (c == ']' && bracket > 0) bracket--;
            else if (c == ':' && paren == 0 && brace == 0 && bracket == 0) return i;
        }
        return -1;
    }

    private static void SkipWhitespaceAndComments(
        string css,
        int styleStartOffset,
        ref int pos,
        bool isLess,
        SourceLineMap lineMap,
        List<WowDiagnostic> diagnostics)
    {
        var len = css.Length;
        while (pos < len)
        {
            if (char.IsWhiteSpace(css[pos])) { pos++; continue; }

            if (pos + 1 < len && css[pos] == '/' && css[pos + 1] == '*')
            {
                var end = css.IndexOf("*/", pos + 2, StringComparison.Ordinal);
                if (end < 0)
                {
                    diagnostics.Add(new WowDiagnostic(
                        "WOW004",
                        "Unterminated block comment '/*' in stylesheet.",
                        WowDiagnosticSeverity.Error,
                        lineMap.GetSpan(styleStartOffset + pos, 2)));
                    pos = len;
                    return;
                }
                pos = end + 2;
                continue;
            }

            if (isLess && pos + 1 < len && css[pos] == '/' && css[pos + 1] == '/')
            {
                pos += 2;
                while (pos < len && css[pos] != '\r' && css[pos] != '\n') pos++;
                continue;
            }

            break;
        }
    }

    private static string StripCommentsForScan(string raw, bool isLess)
    {
        if (!raw.Contains("/*", StringComparison.Ordinal) && (!isLess || !raw.Contains("//", StringComparison.Ordinal)))
        {
            return raw;
        }

        var sb = new StringBuilder(raw.Length);
        var quote = '\0';
        var paren = 0;
        for (var i = 0; i < raw.Length; i++)
        {
            var c = raw[i];
            if (quote != '\0')
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < raw.Length) { sb.Append(raw[++i]); continue; }
                if (c == quote) quote = '\0';
                continue;
            }

            if (c == '"' || c == '\'')
            {
                quote = c;
                sb.Append(c);
                continue;
            }

            if (c == '(') paren++;
            else if (c == ')' && paren > 0) paren--;

            if (c == '/' && i + 1 < raw.Length && raw[i + 1] == '*')
            {
                var end = raw.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0) break;
                i = end + 1;
                sb.Append(' ');
                continue;
            }

            if (isLess && paren == 0 && c == '/' && i + 1 < raw.Length && raw[i + 1] == '/')
            {
                while (i < raw.Length && raw[i] != '\r' && raw[i] != '\n') i++;
                sb.Append(' ');
                continue;
            }

            sb.Append(c);
        }
        return sb.ToString();
    }

    // =========================================================================
    // 3. Scoped LESS Evaluator
    // =========================================================================

    private sealed class EvalContext
    {
        public string FullSource { get; }
        public SourceLineMap LineMap { get; }
        public List<WowDiagnostic> Diagnostics { get; }
        public bool IsLess { get; }
        public string? SourceFilePath { get; }
        public int StyleSourceOrder { get; }
        public HashSet<LessMixinDef> ActiveMixins { get; } = new HashSet<LessMixinDef>();
        public int MixinDepth { get; set; }
        public int VariableDepth { get; set; }

        public EvalContext(
            string fullSource,
            SourceLineMap lineMap,
            List<WowDiagnostic> diagnostics,
            bool isLess,
            string? sourceFilePath = null,
            int styleSourceOrder = 0)
        {
            FullSource = fullSource;
            LineMap = lineMap;
            Diagnostics = diagnostics;
            IsLess = isLess;
            SourceFilePath = sourceFilePath;
            StyleSourceOrder = styleSourceOrder;
        }
    }

    private sealed class LessVarEntry
    {
        public string Name { get; }
        public string RawValue { get; }
        public WowSourceSpan ValueSpan { get; }
        public LessScope DefiningScope { get; }
        public bool IsEvaluating { get; set; }
        public bool IsEvaluated { get; set; }
        public LessEvalValue EvaluatedValue { get; set; }

        public LessVarEntry(string name, string rawValue, WowSourceSpan valueSpan, LessScope definingScope)
        {
            Name = name;
            RawValue = rawValue;
            ValueSpan = valueSpan;
            DefiningScope = definingScope;
        }
    }

    private sealed class LessMixinEntry
    {
        public LessMixinDef Definition { get; }
        public LessScope DefiningScope { get; }

        public LessMixinEntry(LessMixinDef definition, LessScope definingScope)
        {
            Definition = definition;
            DefiningScope = definingScope;
        }
    }

    private sealed class LessScope
    {
        public LessScope? Parent { get; }
        public LessScope? FallbackParent { get; }
        public Dictionary<string, LessVarEntry> Variables { get; } = new Dictionary<string, LessVarEntry>(StringComparer.Ordinal);
        public Dictionary<string, List<LessMixinEntry>> Mixins { get; } = new Dictionary<string, List<LessMixinEntry>>(StringComparer.Ordinal);

        public LessScope(LessScope? parent, LessScope? fallbackParent = null)
        {
            Parent = parent;
            FallbackParent = fallbackParent;
        }

        public void DefineVariable(string name, string rawValue, WowSourceSpan valueSpan)
        {
            Variables[name] = new LessVarEntry(name, rawValue, valueSpan, this);
        }

        public void DefinePreEvaluatedVariable(string name, LessEvalValue value, WowSourceSpan span)
        {
            Variables[name] = new LessVarEntry(name, value.ToCssString(), span, this)
            {
                IsEvaluated = true,
                EvaluatedValue = value
            };
        }

        public bool TryResolveVariable(string name, out LessVarEntry? entry)
        {
            return TryResolveVariable(name, out entry, visited: null);
        }

        private bool TryResolveVariable(string name, out LessVarEntry? entry, HashSet<LessScope>? visited)
        {
            // 1. Exhaust full lexical parent chain first (defining scope takes precedence)
            for (var s = this; s != null; s = s.Parent)
            {
                if (s.Variables.TryGetValue(name, out entry))
                {
                    return true;
                }
            }

            // 2. Traverse inherited mixin caller-scope fallbacks along the lexical chain
            for (var s = this; s != null; s = s.Parent)
            {
                if (s.FallbackParent != null)
                {
                    visited ??= new HashSet<LessScope>();
                    if (visited.Add(s.FallbackParent) &&
                        s.FallbackParent.TryResolveVariable(name, out entry, visited))
                    {
                        return true;
                    }
                }
            }

            entry = null;
            return false;
        }

        public void DefineMixin(LessMixinDef def)
        {
            if (!Mixins.TryGetValue(def.Name, out var list))
            {
                list = new List<LessMixinEntry>();
                Mixins[def.Name] = list;
            }
            list.Add(new LessMixinEntry(def, this));
        }

        public bool TryResolveMatchingMixin(
            string name,
            List<LessMixinArg> args,
            out LessMixinEntry? matched,
            out bool anyNameDefined)
        {
            anyNameDefined = false;
            return TryResolveMatchingMixin(name, args, out matched, ref anyNameDefined, visited: null);
        }

        private bool TryResolveMatchingMixin(
            string name,
            List<LessMixinArg> args,
            out LessMixinEntry? matched,
            ref bool anyNameDefined,
            HashSet<LessScope>? visited)
        {
            for (var s = this; s != null; s = s.Parent)
            {
                if (s.Mixins.TryGetValue(name, out var entries) && entries.Count > 0)
                {
                    anyNameDefined = true;
                    for (var i = entries.Count - 1; i >= 0; i--)
                    {
                        if (CanBindArguments(entries[i].Definition, args))
                        {
                            matched = entries[i];
                            return true;
                        }
                    }
                }
            }

            for (var s = this; s != null; s = s.Parent)
            {
                if (s.FallbackParent != null)
                {
                    visited ??= new HashSet<LessScope>();
                    if (visited.Add(s.FallbackParent) &&
                        s.FallbackParent.TryResolveMatchingMixin(name, args, out matched, ref anyNameDefined, visited))
                    {
                        return true;
                    }
                }
            }

            matched = null;
            return false;
        }
    }

    private static void EvaluateBlock(
        LessBlock block,
        LessScope parentScope,
        string parentSelector,
        WowSourceSpan parentSelectorSpan,
        WowCssRule? targetRule,
        List<WowCssRule> outputRules,
        EvalContext ctx)
    {
        var scope = new LessScope(parentScope);

        // Pass 1: register hoisted variables & mixin definitions in this lexical scope
        if (ctx.IsLess)
        {
            for (var i = 0; i < block.Statements.Count; i++)
            {
                var stmt = block.Statements[i];
                if (stmt is LessVarDecl vd)
                {
                    scope.DefineVariable(vd.Name, vd.RawValue, vd.ValueSpan);
                }
                else if (stmt is LessMixinDef md)
                {
                    scope.DefineMixin(md);
                }
                else if (stmt is LessRuleNode rn &&
                         rn.RawSelector.Length > 1 &&
                         rn.RawSelector[0] == '.' &&
                         IsValidLessIdent(rn.RawSelector.Substring(1)))
                {
                    // Plain single-class CSS rules can also be invoked as parameterless LESS mixins
                    var implicitMixin = new LessMixinDef(
                        rn.RawSelector.Substring(1),
                        new List<LessMixinParam>(),
                        rn.Body,
                        isParametric: false,
                        rn.SelectorSpan);
                    scope.DefineMixin(implicitMixin);
                }
            }
        }

        // Pass 2: expand declarations, mixin calls, and nested rules in source order
        for (var i = 0; i < block.Statements.Count; i++)
        {
            var stmt = block.Statements[i];
            if (stmt is LessVarDecl || stmt is LessMixinDef)
            {
                continue;
            }

            if (stmt is LessDeclNode decl)
            {
                if (targetRule is null)
                {
                    ctx.Diagnostics.Add(new WowDiagnostic(
                        "WOW008",
                        $"CSS declaration '{decl.RawProperty}: {decl.RawValue}' is not inside a rule.",
                        WowDiagnosticSeverity.Warning,
                        decl.Span));
                    continue;
                }

                var prop = ctx.IsLess
                    ? ExpandInterpolations(decl.RawProperty, scope, decl.PropertySpan, ctx)
                    : decl.RawProperty;

                string finalValue;
                WowSourceSpan finalSpan;

                if (ctx.IsLess)
                {
                    var evalVal = EvaluateValueExpression(decl.RawValue, prop, scope, decl.ValueSpan, ctx);
                    finalValue = evalVal.ToCssString();
                    // Preserve exact unwrapped span when raw value was already a direct {token.*} expression
                    finalSpan = IsDirectSingleBraceExpression(decl.RawValue) &&
                                string.Equals(finalValue, decl.RawValue.Trim(), StringComparison.Ordinal)
                        ? decl.UnwrappedTokenSpan
                        : decl.ValueSpan;
                }
                else
                {
                    finalValue = decl.RawValue;
                    finalSpan = decl.UnwrappedTokenSpan;
                }

                targetRule.Declarations.Add(new WowCssDeclaration(
                    prop,
                    finalValue,
                    decl.Span.StartLine,
                    finalSpan,
                    decl.PropertySpan));
            }
            else if (stmt is LessMixinCall call)
            {
                InvokeMixin(call, scope, parentSelector, parentSelectorSpan, targetRule, outputRules, ctx);
            }
            else if (stmt is LessRuleNode rule)
            {
                var expandedSelector = ctx.IsLess
                    ? ExpandInterpolations(rule.RawSelector, scope, rule.SelectorSpan, ctx)
                    : rule.RawSelector;

                var resolvedSelector = ResolveSelector(parentSelector, expandedSelector);
                var childRule = new WowCssRule(
                    resolvedSelector,
                    rule.SelectorSpan.StartLine,
                    rule.SelectorSpan,
                    ctx.SourceFilePath,
                    ctx.StyleSourceOrder);
                outputRules.Add(childRule);

                EvaluateBlock(rule.Body, scope, resolvedSelector, rule.SelectorSpan, childRule, outputRules, ctx);
            }
        }
    }

    private static void InvokeMixin(
        LessMixinCall call,
        LessScope callerScope,
        string parentSelector,
        WowSourceSpan parentSelectorSpan,
        WowCssRule? targetRule,
        List<WowCssRule> outputRules,
        EvalContext ctx)
    {
        if (!callerScope.TryResolveMatchingMixin(call.Name, call.Arguments, out var matched, out var anyNameDefined) || matched is null)
        {
            ctx.Diagnostics.Add(new WowDiagnostic(
                "WOW013",
                anyNameDefined
                    ? $"No overload of LESS mixin '.{call.Name}' matches {call.Arguments.Count} argument(s)."
                    : $"Undefined LESS mixin '.{call.Name}'.",
                WowDiagnosticSeverity.Error,
                call.Span));
            return;
        }

        if (ctx.ActiveMixins.Contains(matched.Definition) || ctx.MixinDepth >= MaxMixinDepth)
        {
            ctx.Diagnostics.Add(new WowDiagnostic(
                "WOW014",
                $"Circular LESS mixin invocation detected for '.{call.Name}'.",
                WowDiagnosticSeverity.Error,
                call.Span));
            return;
        }

        // Evaluate arguments in caller scope before entering mixin scope
        var evaluatedArgs = new List<(string? NamedParam, LessEvalValue Value, WowSourceSpan Span)>(call.Arguments.Count);
        for (var i = 0; i < call.Arguments.Count; i++)
        {
            var arg = call.Arguments[i];
            var val = EvaluateValueExpression(arg.RawValue, propertyName: string.Empty, callerScope, arg.ValueSpan, ctx);
            evaluatedArgs.Add((arg.NamedParam, val, arg.ValueSpan));
        }

        // Create mixin invocation scope inheriting from defining scope (plus fallback variables from caller)
        var mixinScope = new LessScope(matched.DefiningScope, fallbackParent: callerScope);
        BindMixinParameters(matched.Definition, evaluatedArgs, mixinScope, call.Span, ctx);

        ctx.ActiveMixins.Add(matched.Definition);
        ctx.MixinDepth++;
        try
        {
            EvaluateBlock(
                matched.Definition.Body,
                mixinScope,
                parentSelector,
                parentSelectorSpan,
                targetRule,
                outputRules,
                ctx);
        }
        finally
        {
            ctx.MixinDepth--;
            ctx.ActiveMixins.Remove(matched.Definition);
        }
    }

    private static bool CanBindArguments(LessMixinDef def, List<LessMixinArg> args)
    {
        if (args.Count > def.Parameters.Count) return false;

        var bound = new bool[def.Parameters.Count];
        var nextPositional = 0;

        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (arg.NamedParam != null)
            {
                var found = -1;
                for (var p = 0; p < def.Parameters.Count; p++)
                {
                    if (string.Equals(def.Parameters[p].Name, arg.NamedParam, StringComparison.Ordinal))
                    {
                        found = p;
                        break;
                    }
                }
                if (found < 0 || bound[found]) return false;
                bound[found] = true;
            }
            else
            {
                while (nextPositional < def.Parameters.Count && bound[nextPositional]) nextPositional++;
                if (nextPositional >= def.Parameters.Count) return false;
                bound[nextPositional] = true;
                nextPositional++;
            }
        }

        for (var p = 0; p < def.Parameters.Count; p++)
        {
            if (!bound[p] && def.Parameters[p].DefaultRawValue is null)
            {
                return false;
            }
        }

        return true;
    }

    private static void BindMixinParameters(
        LessMixinDef def,
        List<(string? NamedParam, LessEvalValue Value, WowSourceSpan Span)> args,
        LessScope mixinScope,
        WowSourceSpan callSpan,
        EvalContext ctx)
    {
        var bound = new bool[def.Parameters.Count];
        var nextPositional = 0;

        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (arg.NamedParam != null)
            {
                for (var p = 0; p < def.Parameters.Count; p++)
                {
                    if (string.Equals(def.Parameters[p].Name, arg.NamedParam, StringComparison.Ordinal))
                    {
                        mixinScope.DefinePreEvaluatedVariable(def.Parameters[p].Name, arg.Value, arg.Span);
                        bound[p] = true;
                        break;
                    }
                }
            }
            else
            {
                while (nextPositional < def.Parameters.Count && bound[nextPositional]) nextPositional++;
                if (nextPositional < def.Parameters.Count)
                {
                    mixinScope.DefinePreEvaluatedVariable(def.Parameters[nextPositional].Name, arg.Value, arg.Span);
                    bound[nextPositional] = true;
                    nextPositional++;
                }
            }
        }

        // Evaluate default parameter expressions left-to-right so e.g. (@w, @h: @w) sees @w
        for (var p = 0; p < def.Parameters.Count; p++)
        {
            if (!bound[p] && def.Parameters[p].DefaultRawValue != null)
            {
                var defVal = EvaluateValueExpression(
                    def.Parameters[p].DefaultRawValue!,
                    propertyName: string.Empty,
                    mixinScope,
                    def.Parameters[p].DefaultValueSpan.IsEmpty ? callSpan : def.Parameters[p].DefaultValueSpan,
                    ctx);
                mixinScope.DefinePreEvaluatedVariable(def.Parameters[p].Name, defVal, def.Parameters[p].DefaultValueSpan);
            }
        }
    }

    private static string ExpandInterpolations(string text, LessScope scope, WowSourceSpan span, EvalContext ctx)
    {
        if (!text.Contains("@{", StringComparison.Ordinal)) return text;

        var sb = new StringBuilder(text.Length);
        var pos = 0;
        while (pos < text.Length)
        {
            if (text[pos] == '@' && pos + 1 < text.Length && text[pos + 1] == '{')
            {
                var close = text.IndexOf('}', pos + 2);
                if (close > pos + 2)
                {
                    var varName = text.Substring(pos + 2, close - pos - 2).Trim();
                    var resolved = EvaluateVariable(varName, scope, span, ctx);
                    sb.Append(UnquoteForInterpolation(resolved.ToCssString()));
                    pos = close + 1;
                    continue;
                }
            }
            sb.Append(text[pos++]);
        }
        return sb.ToString();
    }

    private static string UnquoteForInterpolation(string value)
    {
        if (value.Length >= 2 &&
            ((value[0] == '"' && value[value.Length - 1] == '"') ||
             (value[0] == '\'' && value[value.Length - 1] == '\'')))
        {
            return value.Substring(1, value.Length - 2);
        }
        return value;
    }

    private static LessEvalValue EvaluateVariable(string name, LessScope scope, WowSourceSpan useSpan, EvalContext ctx)
    {
        if (!scope.TryResolveVariable(name, out var entry) || entry is null)
        {
            ctx.Diagnostics.Add(new WowDiagnostic(
                "WOW012",
                $"Undefined LESS variable '@{name}'.",
                WowDiagnosticSeverity.Error,
                useSpan));
            return LessEvalValue.FromRaw("@" + name);
        }

        if (entry.IsEvaluated) return entry.EvaluatedValue;

        if (entry.IsEvaluating || ctx.VariableDepth >= MaxVariableDepth)
        {
            ctx.Diagnostics.Add(new WowDiagnostic(
                "WOW012",
                $"Circular LESS variable reference involving '@{name}'.",
                WowDiagnosticSeverity.Error,
                useSpan));
            return LessEvalValue.FromRaw("@" + name);
        }

        entry.IsEvaluating = true;
        ctx.VariableDepth++;
        try
        {
            var val = EvaluateValueExpression(entry.RawValue, propertyName: string.Empty, entry.DefiningScope, entry.ValueSpan, ctx);
            entry.EvaluatedValue = val;
            entry.IsEvaluated = true;
            return val;
        }
        finally
        {
            ctx.VariableDepth--;
            entry.IsEvaluating = false;
        }
    }

    // =========================================================================
    // 4. LESS Expression / Arithmetic / Color Function Evaluator
    // =========================================================================

    private enum LessEvalKind
    {
        RawText = 0,
        Dimension = 1,
        Color = 2,
        CSharpExpr = 3
    }

    private readonly struct LessEvalValue
    {
        public LessEvalKind Kind { get; }
        public double Number { get; }
        public string Unit { get; }
        public byte R { get; }
        public byte G { get; }
        public byte B { get; }
        public byte A { get; }
        public string Text { get; }

        private LessEvalValue(LessEvalKind kind, double number, string unit, byte r, byte g, byte b, byte a, string text)
        {
            Kind = kind;
            Number = number;
            Unit = unit;
            R = r;
            G = g;
            B = b;
            A = a;
            Text = text;
        }

        public static LessEvalValue FromRaw(string text) => new LessEvalValue(LessEvalKind.RawText, 0, string.Empty, 0, 0, 0, 0, text);
        public static LessEvalValue FromDimension(double num, string unit) => new LessEvalValue(LessEvalKind.Dimension, num, unit ?? string.Empty, 0, 0, 0, 0, string.Empty);
        public static LessEvalValue FromColor(byte r, byte g, byte b, byte a, string? original = null) => new LessEvalValue(LessEvalKind.Color, 0, string.Empty, r, g, b, a, original ?? FormatHexColor(r, g, b, a));
        public static LessEvalValue FromCSharp(string expr) => new LessEvalValue(LessEvalKind.CSharpExpr, 0, string.Empty, 0, 0, 0, 0, expr);

        public string ToCssString()
        {
            switch (Kind)
            {
                case LessEvalKind.Dimension:
                    return FormatNumber(Number) + Unit;
                case LessEvalKind.Color:
                    return Text.Length > 0 ? Text : FormatHexColor(R, G, B, A);
                case LessEvalKind.CSharpExpr:
                    return "{" + Text + "}";
                default:
                    return Text;
            }
        }
    }

    private enum ValTokKind
    {
        End = 0,
        Number = 1,
        Variable = 2,
        ColorHex = 3,
        CSharpBrace = 4,
        String = 5,
        Ident = 6,
        LParen = 7,
        RParen = 8,
        Plus = 9,
        Minus = 10,
        Star = 11,
        Slash = 12,
        Comma = 13,
        Other = 14
    }

    private readonly struct ValTok
    {
        public ValTokKind Kind { get; }
        public string Text { get; }
        public double Number { get; }
        public string Unit { get; }
        public bool PrecededBySpace { get; }
        public bool FollowedBySpace { get; }

        public ValTok(ValTokKind kind, string text, double number, string unit, bool precededBySpace, bool followedBySpace)
        {
            Kind = kind;
            Text = text;
            Number = number;
            Unit = unit;
            PrecededBySpace = precededBySpace;
            FollowedBySpace = followedBySpace;
        }
    }

    private static LessEvalValue EvaluateValueExpression(
        string raw,
        string propertyName,
        LessScope scope,
        WowSourceSpan span,
        EvalContext ctx)
    {
        var expanded = ExpandInterpolations(raw, scope, span, ctx).Trim();
        if (expanded.Length == 0) return LessEvalValue.FromRaw(string.Empty);

        var preserveBareSlash =
            string.Equals(propertyName, "grid-column", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(propertyName, "grid-row", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(propertyName, "grid-area", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(propertyName, "font", StringComparison.OrdinalIgnoreCase);

        var tokens = TokenizeValue(expanded);
        var idx = 0;
        var commaGroups = new List<List<LessEvalValue>>();

        while (idx < tokens.Count && tokens[idx].Kind != ValTokKind.End)
        {
            var spaceItems = new List<LessEvalValue>();
            while (idx < tokens.Count && tokens[idx].Kind != ValTokKind.End && tokens[idx].Kind != ValTokKind.Comma)
            {
                var item = ParseAdditive(tokens, ref idx, scope, span, ctx, allowBareSlash: !preserveBareSlash, insideParens: false);
                spaceItems.Add(item);
            }
            commaGroups.Add(spaceItems);
            if (idx < tokens.Count && tokens[idx].Kind == ValTokKind.Comma)
            {
                idx++;
            }
        }

        if (commaGroups.Count == 1 && commaGroups[0].Count == 1)
        {
            return commaGroups[0][0];
        }

        var sb = new StringBuilder();
        for (var g = 0; g < commaGroups.Count; g++)
        {
            if (g > 0) sb.Append(", ");
            var items = commaGroups[g];
            for (var j = 0; j < items.Count; j++)
            {
                if (j > 0) sb.Append(' ');
                sb.Append(items[j].ToCssString());
            }
        }

        return LessEvalValue.FromRaw(sb.ToString());
    }

    private static LessEvalValue ParseAdditive(
        List<ValTok> tokens,
        ref int idx,
        LessScope scope,
        WowSourceSpan span,
        EvalContext ctx,
        bool allowBareSlash,
        bool insideParens,
        bool insideCalc = false)
    {
        var left = ParseMultiplicative(tokens, ref idx, scope, span, ctx, allowBareSlash, insideParens, insideCalc);

        while (idx < tokens.Count)
        {
            var tok = tokens[idx];
            if (tok.Kind != ValTokKind.Plus && tok.Kind != ValTokKind.Minus) break;

            // Outside parens: '8px -4px' (space before '-', NO space after '-') starts a separate negative CSS value!
            if (!insideParens && tok.PrecededBySpace && !tok.FollowedBySpace)
            {
                break;
            }

            // Only perform arithmetic on numeric/dynamic operands (or raw calc sub-expressions inside calc())
            if (left.Kind != LessEvalKind.Dimension && left.Kind != LessEvalKind.CSharpExpr &&
                !(insideCalc && left.Kind == LessEvalKind.RawText))
            {
                break;
            }

            idx++;
            var right = ParseMultiplicative(tokens, ref idx, scope, span, ctx, allowBareSlash, insideParens, insideCalc);
            left = ApplyBinaryOp(tok.Kind == ValTokKind.Plus ? '+' : '-', left, right, span, ctx, insideCalc);
        }

        return left;
    }

    private static LessEvalValue ParseMultiplicative(
        List<ValTok> tokens,
        ref int idx,
        LessScope scope,
        WowSourceSpan span,
        EvalContext ctx,
        bool allowBareSlash,
        bool insideParens,
        bool insideCalc = false)
    {
        var left = ParseUnary(tokens, ref idx, scope, span, ctx, allowBareSlash, insideParens, insideCalc);

        while (idx < tokens.Count)
        {
            var tok = tokens[idx];
            if (tok.Kind != ValTokKind.Star && tok.Kind != ValTokKind.Slash) break;
            if (tok.Kind == ValTokKind.Slash && !allowBareSlash && !insideParens) break;

            if (left.Kind != LessEvalKind.Dimension && left.Kind != LessEvalKind.CSharpExpr &&
                !(insideCalc && left.Kind == LessEvalKind.RawText))
            {
                break;
            }

            idx++;
            var right = ParseUnary(tokens, ref idx, scope, span, ctx, allowBareSlash, insideParens, insideCalc);
            left = ApplyBinaryOp(tok.Kind == ValTokKind.Star ? '*' : '/', left, right, span, ctx, insideCalc);
        }

        return left;
    }

    private static LessEvalValue ParseUnary(
        List<ValTok> tokens,
        ref int idx,
        LessScope scope,
        WowSourceSpan span,
        EvalContext ctx,
        bool allowBareSlash,
        bool insideParens,
        bool insideCalc = false)
    {
        if (idx < tokens.Count && (tokens[idx].Kind == ValTokKind.Minus || tokens[idx].Kind == ValTokKind.Plus))
        {
            var isNeg = tokens[idx].Kind == ValTokKind.Minus;
            // Peek next token: only treat as unary sign if followed by number, variable, paren, or C# expr
            if (idx + 1 < tokens.Count &&
                (tokens[idx + 1].Kind == ValTokKind.Number ||
                 tokens[idx + 1].Kind == ValTokKind.Variable ||
                 tokens[idx + 1].Kind == ValTokKind.LParen ||
                 tokens[idx + 1].Kind == ValTokKind.CSharpBrace))
            {
                idx++;
                var operand = ParseUnary(tokens, ref idx, scope, span, ctx, allowBareSlash, insideParens, insideCalc);
                if (!isNeg) return operand;
                if (operand.Kind == LessEvalKind.Dimension)
                {
                    return LessEvalValue.FromDimension(-operand.Number, operand.Unit);
                }
                if (operand.Kind == LessEvalKind.CSharpExpr)
                {
                    return LessEvalValue.FromCSharp($"(-({operand.Text}))");
                }
                return LessEvalValue.FromRaw("-" + operand.ToCssString());
            }
        }

        return ParsePrimary(tokens, ref idx, scope, span, ctx, allowBareSlash, insideCalc);
    }

    private static LessEvalValue ParsePrimary(
        List<ValTok> tokens,
        ref int idx,
        LessScope scope,
        WowSourceSpan span,
        EvalContext ctx,
        bool allowBareSlash,
        bool insideCalc = false)
    {
        if (idx >= tokens.Count || tokens[idx].Kind == ValTokKind.End)
        {
            return LessEvalValue.FromRaw(string.Empty);
        }

        var tok = tokens[idx];
        switch (tok.Kind)
        {
            case ValTokKind.Number:
                idx++;
                return LessEvalValue.FromDimension(tok.Number, tok.Unit);

            case ValTokKind.Variable:
                idx++;
                return EvaluateVariable(tok.Text, scope, span, ctx);

            case ValTokKind.ColorHex:
                idx++;
                if (CssValueParser.TryParseColor(tok.Text, out var hr, out var hg, out var hb, out var ha))
                {
                    return LessEvalValue.FromColor(hr, hg, hb, ha, tok.Text);
                }
                return LessEvalValue.FromRaw(tok.Text);

            case ValTokKind.CSharpBrace:
                idx++;
                return LessEvalValue.FromCSharp(tok.Text);

            case ValTokKind.String:
                idx++;
                return LessEvalValue.FromRaw(tok.Text);

            case ValTokKind.LParen:
                idx++;
                var inner = ParseAdditive(tokens, ref idx, scope, span, ctx, allowBareSlash: true, insideParens: true, insideCalc: insideCalc);
                if (idx < tokens.Count && tokens[idx].Kind == ValTokKind.RParen)
                {
                    idx++;
                }
                else
                {
                    ctx.Diagnostics.Add(new WowDiagnostic(
                        "WOW015",
                        "Unclosed '(' in LESS expression.",
                        WowDiagnosticSeverity.Error,
                        span));
                }
                if (insideCalc && inner.Kind == LessEvalKind.RawText && !string.IsNullOrEmpty(inner.Text))
                {
                    return LessEvalValue.FromRaw("(" + inner.Text + ")");
                }
                return inner;

            case ValTokKind.Ident:
                idx++;
                // Function call: ident(...)
                if (idx < tokens.Count && tokens[idx].Kind == ValTokKind.LParen && !tokens[idx].PrecededBySpace)
                {
                    return ParseFunctionCall(tok.Text, tokens, ref idx, scope, span, ctx);
                }
                if (CssValueParser.TryParseColor(tok.Text, out var nr, out var ng, out var nb, out var na))
                {
                    return LessEvalValue.FromColor(nr, ng, nb, na, tok.Text);
                }
                return LessEvalValue.FromRaw(tok.Text);

            default:
                idx++;
                return LessEvalValue.FromRaw(tok.Text);
        }
    }

    private static LessEvalValue ParseFunctionCall(
        string fnName,
        List<ValTok> tokens,
        ref int idx,
        LessScope scope,
        WowSourceSpan span,
        EvalContext ctx)
    {
        idx++; // consume '('

        // Special handling for CSS url(...) -> preserve unquoted URLs verbatim (no injected spaces around ':', '/', '.')
        if (string.Equals(fnName, "url", StringComparison.OrdinalIgnoreCase))
        {
            var sb = new StringBuilder("url(");
            var depth = 1;
            var first = true;
            while (idx < tokens.Count && tokens[idx].Kind != ValTokKind.End && depth > 0)
            {
                var t = tokens[idx++];
                if (t.Kind == ValTokKind.RParen)
                {
                    depth--;
                    if (depth > 0) sb.Append(')');
                    continue;
                }
                if (t.Kind == ValTokKind.LParen) depth++;
                if (!first && t.PrecededBySpace) sb.Append(' ');
                sb.Append(t.Kind == ValTokKind.Variable ? EvaluateVariable(t.Text, scope, span, ctx).ToCssString() : t.Text);
                first = false;
            }
            sb.Append(')');
            return LessEvalValue.FromRaw(sb.ToString());
        }

        // Special handling for CSS calc(...) -> substitute LESS variables/multiplications, preserve mixed-unit CSS calc()
        if (string.Equals(fnName, "calc", StringComparison.OrdinalIgnoreCase))
        {
            var sb = new StringBuilder("calc(");
            var depth = 1;
            var first = true;
            var expectValue = true;
            while (idx < tokens.Count && tokens[idx].Kind != ValTokKind.End && depth > 0)
            {
                var t = tokens[idx];
                if (t.Kind == ValTokKind.RParen)
                {
                    depth--;
                    idx++;
                    if (depth > 0) sb.Append(')');
                    expectValue = false;
                    continue;
                }
                if ((t.Kind == ValTokKind.Plus || t.Kind == ValTokKind.Minus) && !expectValue)
                {
                    sb.Append(' ').Append(t.Text).Append(' ');
                    idx++;
                    first = true;
                    expectValue = true;
                    continue;
                }
                // Evaluate unary/multiplicative/parenthesized sub-expression (e.g. -10px, @pad * 2, 2 * (10% + 4px)) inside calc()
                if (t.Kind == ValTokKind.Variable ||
                    t.Kind == ValTokKind.Number ||
                    t.Kind == ValTokKind.CSharpBrace ||
                    t.Kind == ValTokKind.LParen ||
                    (expectValue && (t.Kind == ValTokKind.Minus || t.Kind == ValTokKind.Plus)))
                {
                    if (!first && t.PrecededBySpace) sb.Append(' ');
                    var term = ParseMultiplicative(tokens, ref idx, scope, span, ctx, allowBareSlash: true, insideParens: false, insideCalc: true);
                    sb.Append(term.ToCssString());
                    first = false;
                    expectValue = false;
                    continue;
                }
                if (!first && t.PrecededBySpace) sb.Append(' ');
                sb.Append(t.Text);
                idx++;
                first = false;
                expectValue = t.Kind == ValTokKind.Star || t.Kind == ValTokKind.Slash;
            }
            sb.Append(')');
            return LessEvalValue.FromRaw(sb.ToString());
        }

        // Special handling for rgb/rgba/hsl/hsla (supports CSS Color 4 slash syntax: rgb(255 0 0 / 50%))
        var isCssColorFn =
            string.Equals(fnName, "rgb", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(fnName, "rgba", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(fnName, "hsl", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(fnName, "hsla", StringComparison.OrdinalIgnoreCase);

        var args = new List<LessEvalValue>();
        var rawArgBuilder = new StringBuilder();
        var argIndex = 0;

        while (idx < tokens.Count && tokens[idx].Kind != ValTokKind.End && tokens[idx].Kind != ValTokKind.RParen)
        {
            if (argIndex > 0 && rawArgBuilder.Length > 0)
            {
                rawArgBuilder.Append(", ");
            }

            var spaceItems = new List<LessEvalValue>();
            while (idx < tokens.Count &&
                   tokens[idx].Kind != ValTokKind.End &&
                   tokens[idx].Kind != ValTokKind.Comma &&
                   tokens[idx].Kind != ValTokKind.RParen)
            {
                if (isCssColorFn && tokens[idx].Kind == ValTokKind.Slash)
                {
                    spaceItems.Add(LessEvalValue.FromRaw("/"));
                    idx++;
                    continue;
                }

                var item = ParseAdditive(tokens, ref idx, scope, span, ctx, allowBareSlash: !isCssColorFn, insideParens: false);
                spaceItems.Add(item);
            }

            LessEvalValue combinedArg;
            if (spaceItems.Count == 1)
            {
                combinedArg = spaceItems[0];
            }
            else
            {
                var asb = new StringBuilder();
                for (var s = 0; s < spaceItems.Count; s++)
                {
                    if (s > 0) asb.Append(' ');
                    asb.Append(spaceItems[s].ToCssString());
                }
                combinedArg = LessEvalValue.FromRaw(asb.ToString());
            }

            args.Add(combinedArg);
            rawArgBuilder.Append(combinedArg.ToCssString());
            argIndex++;

            if (idx < tokens.Count && tokens[idx].Kind == ValTokKind.Comma)
            {
                idx++;
            }
        }

        if (idx < tokens.Count && tokens[idx].Kind == ValTokKind.RParen)
        {
            idx++;
        }
        else
        {
            ctx.Diagnostics.Add(new WowDiagnostic(
                "WOW015",
                $"Unclosed '(' in LESS function call '{fnName}(...)'.",
                WowDiagnosticSeverity.Error,
                span));
        }

        var lowerFn = fnName.ToLowerInvariant();
        if (lowerFn == "lighten" || lowerFn == "darken" || lowerFn == "fade" || lowerFn == "mix")
        {
            return EvaluateColorFunction(lowerFn, args, span, ctx);
        }

        var reconstructed = $"{fnName}({rawArgBuilder})";
        if (isCssColorFn && CssValueParser.TryParseColor(reconstructed, out var cr, out var cg, out var cb, out var ca))
        {
            return LessEvalValue.FromColor(cr, cg, cb, ca, reconstructed);
        }

        return LessEvalValue.FromRaw(reconstructed);
    }

    private static LessEvalValue EvaluateColorFunction(
        string fnName,
        List<LessEvalValue> args,
        WowSourceSpan span,
        EvalContext ctx)
    {
        if (fnName == "lighten" || fnName == "darken" || fnName == "fade")
        {
            if (args.Count != 2)
            {
                ctx.Diagnostics.Add(new WowDiagnostic(
                    "WOW015",
                    $"LESS color function '{fnName}()' expects 2 arguments, got {args.Count}.",
                    WowDiagnosticSeverity.Error,
                    span));
                return LessEvalValue.FromRaw("transparent");
            }

            if (!TryExtractColorArg(args[0], out var isDynColor, out var cExpr, out var r, out var g, out var b, out var a))
            {
                ctx.Diagnostics.Add(new WowDiagnostic(
                    "WOW015",
                    $"Invalid color argument '{args[0].ToCssString()}' in LESS function '{fnName}()'.",
                    WowDiagnosticSeverity.Error,
                    span));
                return LessEvalValue.FromRaw("transparent");
            }

            if (!TryExtractRatioArg(args[1], out var isDynRatio, out var ratioExpr, out var ratio))
            {
                ctx.Diagnostics.Add(new WowDiagnostic(
                    "WOW015",
                    $"Invalid percentage/amount argument '{args[1].ToCssString()}' in LESS function '{fnName}()'.",
                    WowDiagnosticSeverity.Error,
                    span));
                return LessEvalValue.FromRaw("transparent");
            }

            if (!isDynColor && !isDynRatio)
            {
                if (fnName == "lighten")
                {
                    MixRgba(r, g, b, a, 255, 255, 255, a, ratio, out var or, out var og, out var ob, out var oa);
                    return LessEvalValue.FromColor(or, og, ob, oa);
                }
                if (fnName == "darken")
                {
                    MixRgba(r, g, b, a, 0, 0, 0, a, ratio, out var or, out var og, out var ob, out var oa);
                    return LessEvalValue.FromColor(or, og, ob, oa);
                }
                // fade (match ColorRgba.WithAlpha float precision)
                var alphaFloat = (float)Clamp01(ratio);
                var newAlpha = ClampByte(Math.Round((double)(alphaFloat * 255f), MidpointRounding.AwayFromZero));
                return LessEvalValue.FromColor(r, g, b, newAlpha);
            }

            var colorCode = isDynColor ? cExpr : FormatColorCtor(r, g, b, a);
            var amtCode = isDynRatio ? ratioExpr : FormatFloatLiteral(Clamp01(ratio));

            if (fnName == "lighten") return LessEvalValue.FromCSharp($"FastColor.Lighten({colorCode}, {amtCode})");
            if (fnName == "darken") return LessEvalValue.FromCSharp($"FastColor.Darken({colorCode}, {amtCode})");
            return LessEvalValue.FromCSharp($"({colorCode}).WithAlpha({amtCode})");
        }

        // mix(color1, color2[, weight = 50%])
        if (args.Count < 2 || args.Count > 3)
        {
            ctx.Diagnostics.Add(new WowDiagnostic(
                "WOW015",
                $"LESS color function 'mix()' expects 2 or 3 arguments, got {args.Count}.",
                WowDiagnosticSeverity.Error,
                span));
            return LessEvalValue.FromRaw("transparent");
        }

        if (!TryExtractColorArg(args[0], out var isDynA, out var aExpr, out var ar, out var ag, out var ab, out var aa))
        {
            ctx.Diagnostics.Add(new WowDiagnostic(
                "WOW015",
                $"Invalid first color argument '{args[0].ToCssString()}' in LESS function 'mix()'.",
                WowDiagnosticSeverity.Error,
                span));
            return LessEvalValue.FromRaw("transparent");
        }

        if (!TryExtractColorArg(args[1], out var isDynB, out var bExpr, out var br, out var bg, out var bb, out var ba))
        {
            ctx.Diagnostics.Add(new WowDiagnostic(
                "WOW015",
                $"Invalid second color argument '{args[1].ToCssString()}' in LESS function 'mix()'.",
                WowDiagnosticSeverity.Error,
                span));
            return LessEvalValue.FromRaw("transparent");
        }

        var isDynWeight = false;
        var weightExpr = string.Empty;
        var weight = 0.5;
        if (args.Count == 3 && !TryExtractRatioArg(args[2], out isDynWeight, out weightExpr, out weight))
        {
            ctx.Diagnostics.Add(new WowDiagnostic(
                "WOW015",
                $"Invalid weight argument '{args[2].ToCssString()}' in LESS function 'mix()'.",
                WowDiagnosticSeverity.Error,
                span));
            return LessEvalValue.FromRaw("transparent");
        }

        if (!isDynA && !isDynB && !isDynWeight)
        {
            // Standard LESS mix(a, b, weight): weight applies to first color a -> FastColor.Mix(b, a, weight)
            MixRgba(br, bg, bb, ba, ar, ag, ab, aa, weight, out var mr, out var mg, out var mb, out var ma);
            return LessEvalValue.FromColor(mr, mg, mb, ma);
        }

        var aCode = isDynA ? aExpr : FormatColorCtor(ar, ag, ab, aa);
        var bCode = isDynB ? bExpr : FormatColorCtor(br, bg, bb, ba);
        var wCode = isDynWeight ? weightExpr : FormatFloatLiteral(Clamp01(weight));
        return LessEvalValue.FromCSharp($"FastColor.Mix({bCode}, {aCode}, {wCode})");
    }

    private static bool TryExtractColorArg(
        LessEvalValue val,
        out bool isDynamic,
        out string csharpExpr,
        out byte r,
        out byte g,
        out byte b,
        out byte a)
    {
        isDynamic = false;
        csharpExpr = string.Empty;
        r = g = b = a = 0;

        if (val.Kind == LessEvalKind.Color)
        {
            r = val.R; g = val.G; b = val.B; a = val.A;
            return true;
        }
        if (val.Kind == LessEvalKind.CSharpExpr)
        {
            isDynamic = true;
            csharpExpr = val.Text;
            return true;
        }
        if (val.Kind == LessEvalKind.RawText && CssValueParser.TryParseColor(val.Text, out r, out g, out b, out a))
        {
            return true;
        }
        return false;
    }

    private static bool TryExtractRatioArg(
        LessEvalValue val,
        out bool isDynamic,
        out string csharpExpr,
        out double ratio)
    {
        isDynamic = false;
        csharpExpr = string.Empty;
        ratio = 0.0;

        if (val.Kind == LessEvalKind.Dimension)
        {
            if (string.Equals(val.Unit, "%", StringComparison.Ordinal))
            {
                ratio = val.Number * 0.01;
                return true;
            }
            if (val.Unit.Length == 0)
            {
                ratio = val.Number;
                return true;
            }
            return false;
        }
        if (val.Kind == LessEvalKind.CSharpExpr)
        {
            isDynamic = true;
            csharpExpr = val.Text;
            return true;
        }
        return false;
    }

    private static LessEvalValue ApplyBinaryOp(
        char op,
        LessEvalValue left,
        LessEvalValue right,
        WowSourceSpan span,
        EvalContext ctx,
        bool insideCalc = false)
    {
        // Inside CSS calc(), preserve mixed-unit or parenthesized raw expressions for runtime CSS calc() evaluation.
        if (insideCalc && (left.Kind == LessEvalKind.RawText || right.Kind == LessEvalKind.RawText))
        {
            return LessEvalValue.FromRaw($"{left.ToCssString()} {op} {right.ToCssString()}");
        }

        // Dynamic {token.*} arithmetic lowering
        if (left.Kind == LessEvalKind.CSharpExpr || right.Kind == LessEvalKind.CSharpExpr)
        {
            if (op == '/' && right.Kind == LessEvalKind.Dimension && Math.Abs(right.Number) < 1e-12)
            {
                ctx.Diagnostics.Add(new WowDiagnostic(
                    "WOW015",
                    "Division by zero in LESS expression.",
                    WowDiagnosticSeverity.Error,
                    span));
                return LessEvalValue.FromDimension(0, string.Empty);
            }

            if ((left.Kind != LessEvalKind.CSharpExpr && left.Kind != LessEvalKind.Dimension) ||
                (right.Kind != LessEvalKind.CSharpExpr && right.Kind != LessEvalKind.Dimension))
            {
                ctx.Diagnostics.Add(new WowDiagnostic(
                    "WOW015",
                    $"Invalid operands '{left.ToCssString()} {op} {right.ToCssString()}' in LESS expression.",
                    WowDiagnosticSeverity.Error,
                    span));
                return left;
            }

            // Dynamic {token.*} values are numeric/px floats; reject non-px relative units (%, em, rem, etc.) instead of silently dropping units!
            if (left.Kind == LessEvalKind.Dimension && !IsCompatibleDynamicUnit(left.Unit))
            {
                ctx.Diagnostics.Add(new WowDiagnostic(
                    "WOW015",
                    $"Incompatible unit '{left.Unit}' in dynamic LESS expression '{left.ToCssString()} {op} {right.ToCssString()}'. Only unitless or 'px' dimensions can combine with {{token.*}}.",
                    WowDiagnosticSeverity.Error,
                    span));
                return left;
            }
            if (right.Kind == LessEvalKind.Dimension && !IsCompatibleDynamicUnit(right.Unit))
            {
                ctx.Diagnostics.Add(new WowDiagnostic(
                    "WOW015",
                    $"Incompatible unit '{right.Unit}' in dynamic LESS expression '{left.ToCssString()} {op} {right.ToCssString()}'. Only unitless or 'px' dimensions can combine with {{token.*}}.",
                    WowDiagnosticSeverity.Error,
                    span));
                return left;
            }

            var lCode = left.Kind == LessEvalKind.CSharpExpr
                ? WrapCompoundCSharpOperand(left.Text)
                : FormatFloatLiteral(left.Number);
            var rCode = right.Kind == LessEvalKind.CSharpExpr
                ? WrapCompoundCSharpOperand(right.Text)
                : FormatFloatLiteral(right.Number);
            return LessEvalValue.FromCSharp($"({lCode} {op} {rCode})");
        }

        if (left.Kind != LessEvalKind.Dimension || right.Kind != LessEvalKind.Dimension)
        {
            ctx.Diagnostics.Add(new WowDiagnostic(
                "WOW015",
                $"Cannot apply operator '{op}' to '{left.ToCssString()}' and '{right.ToCssString()}'.",
                WowDiagnosticSeverity.Error,
                span));
            return left;
        }

        var lUnit = left.Unit;
        var rUnit = right.Unit;

        if (op == '+' || op == '-')
        {
            string resultUnit;
            if (string.Equals(lUnit, rUnit, StringComparison.OrdinalIgnoreCase)) resultUnit = lUnit;
            else if (lUnit.Length == 0) resultUnit = rUnit;
            else if (rUnit.Length == 0) resultUnit = lUnit;
            else if (insideCalc)
            {
                return LessEvalValue.FromRaw($"{left.ToCssString()} {op} {right.ToCssString()}");
            }
            else
            {
                ctx.Diagnostics.Add(new WowDiagnostic(
                    "WOW015",
                    $"Incompatible units '{lUnit}' and '{rUnit}' in LESS arithmetic.",
                    WowDiagnosticSeverity.Error,
                    span));
                return left;
            }

            var val = op == '+' ? left.Number + right.Number : left.Number - right.Number;
            return LessEvalValue.FromDimension(val, resultUnit);
        }

        if (op == '*')
        {
            string resultUnit;
            if (lUnit.Length == 0) resultUnit = rUnit;
            else if (rUnit.Length == 0) resultUnit = lUnit;
            else if (string.Equals(lUnit, rUnit, StringComparison.OrdinalIgnoreCase)) resultUnit = lUnit;
            else
            {
                ctx.Diagnostics.Add(new WowDiagnostic(
                    "WOW015",
                    $"Incompatible units '{lUnit}' and '{rUnit}' in LESS multiplication.",
                    WowDiagnosticSeverity.Error,
                    span));
                return left;
            }

            return LessEvalValue.FromDimension(left.Number * right.Number, resultUnit);
        }

        // Division '/'
        if (Math.Abs(right.Number) < 1e-12)
        {
            ctx.Diagnostics.Add(new WowDiagnostic(
                "WOW015",
                "Division by zero in LESS expression.",
                WowDiagnosticSeverity.Error,
                span));
            return LessEvalValue.FromDimension(0, lUnit);
        }

        string divUnit;
        if (rUnit.Length == 0) divUnit = lUnit;
        else if (string.Equals(lUnit, rUnit, StringComparison.OrdinalIgnoreCase)) divUnit = string.Empty;
        else if (lUnit.Length == 0) divUnit = rUnit;
        else
        {
            ctx.Diagnostics.Add(new WowDiagnostic(
                "WOW015",
                $"Incompatible units '{lUnit}' and '{rUnit}' in LESS division.",
                WowDiagnosticSeverity.Error,
                span));
            return left;
        }

        return LessEvalValue.FromDimension(left.Number / right.Number, divUnit);
    }

    private static List<ValTok> TokenizeValue(string s)
    {
        var tokens = new List<ValTok>();
        var pos = 0;
        var len = s.Length;

        while (pos < len)
        {
            var wsStart = pos;
            while (pos < len && char.IsWhiteSpace(s[pos])) pos++;
            var precededBySpace = pos > wsStart;
            if (pos >= len) break;

            var c = s[pos];

            if (c == '(')
            {
                pos++;
                tokens.Add(new ValTok(ValTokKind.LParen, "(", 0, string.Empty, precededBySpace, PeekWs(s, pos)));
                continue;
            }
            if (c == ')')
            {
                pos++;
                tokens.Add(new ValTok(ValTokKind.RParen, ")", 0, string.Empty, precededBySpace, PeekWs(s, pos)));
                continue;
            }
            if (c == ',')
            {
                pos++;
                tokens.Add(new ValTok(ValTokKind.Comma, ",", 0, string.Empty, precededBySpace, PeekWs(s, pos)));
                continue;
            }
            if (c == '+')
            {
                pos++;
                tokens.Add(new ValTok(ValTokKind.Plus, "+", 0, string.Empty, precededBySpace, PeekWs(s, pos)));
                continue;
            }
            if (c == '-')
            {
                // Identifier starting with '-' (e.g. '-webkit-...' or '--custom-prop')
                if (pos + 1 < len && (IsAsciiLetter(s[pos + 1]) || s[pos + 1] == '-' || s[pos + 1] == '_'))
                {
                    var idStart = pos++;
                    while (pos < len && IsIdentChar(s[pos])) pos++;
                    tokens.Add(new ValTok(ValTokKind.Ident, s.Substring(idStart, pos - idStart), 0, string.Empty, precededBySpace, PeekWs(s, pos)));
                    continue;
                }
                pos++;
                tokens.Add(new ValTok(ValTokKind.Minus, "-", 0, string.Empty, precededBySpace, PeekWs(s, pos)));
                continue;
            }
            if (c == '*')
            {
                pos++;
                tokens.Add(new ValTok(ValTokKind.Star, "*", 0, string.Empty, precededBySpace, PeekWs(s, pos)));
                continue;
            }
            if (c == '/')
            {
                pos++;
                tokens.Add(new ValTok(ValTokKind.Slash, "/", 0, string.Empty, precededBySpace, PeekWs(s, pos)));
                continue;
            }
            if (c == '"' || c == '\'')
            {
                var q = c;
                var start = pos++;
                while (pos < len)
                {
                    if (s[pos] == '\\' && pos + 1 < len) { pos += 2; continue; }
                    if (s[pos] == q) { pos++; break; }
                    pos++;
                }
                tokens.Add(new ValTok(ValTokKind.String, s.Substring(start, pos - start), 0, string.Empty, precededBySpace, PeekWs(s, pos)));
                continue;
            }
            if (c == '{')
            {
                var start = pos;
                if (WowUiLexer.TrySkipBalancedBraces(s, ref pos, len))
                {
                    var inner = s.Substring(start + 1, pos - start - 2).Trim();
                    tokens.Add(new ValTok(ValTokKind.CSharpBrace, inner, 0, string.Empty, precededBySpace, PeekWs(s, pos)));
                    continue;
                }
                pos++;
                tokens.Add(new ValTok(ValTokKind.Other, "{", 0, string.Empty, precededBySpace, PeekWs(s, pos)));
                continue;
            }
            if (c == '@')
            {
                var nameStart = pos + 1;
                var cursor = nameStart;
                while (cursor < len && IsLessIdentChar(s[cursor])) cursor++;
                if (cursor > nameStart)
                {
                    var name = s.Substring(nameStart, cursor - nameStart);
                    pos = cursor;
                    tokens.Add(new ValTok(ValTokKind.Variable, name, 0, string.Empty, precededBySpace, PeekWs(s, pos)));
                    continue;
                }
                pos++;
                tokens.Add(new ValTok(ValTokKind.Other, "@", 0, string.Empty, precededBySpace, PeekWs(s, pos)));
                continue;
            }
            if (c == '#')
            {
                var start = pos++;
                while (pos < len && IsHexChar(s[pos])) pos++;
                tokens.Add(new ValTok(ValTokKind.ColorHex, s.Substring(start, pos - start), 0, string.Empty, precededBySpace, PeekWs(s, pos)));
                continue;
            }
            if (IsAsciiDigit(c) || (c == '.' && pos + 1 < len && IsAsciiDigit(s[pos + 1])))
            {
                var numStart = pos;
                while (pos < len && IsAsciiDigit(s[pos])) pos++;
                if (pos < len && s[pos] == '.' && pos + 1 < len && IsAsciiDigit(s[pos + 1]))
                {
                    pos++;
                    while (pos < len && IsAsciiDigit(s[pos])) pos++;
                }
                var numStr = s.Substring(numStart, pos - numStart);
                var unitStart = pos;
                if (pos < len && s[pos] == '%')
                {
                    pos++;
                }
                else
                {
                    while (pos < len && IsAsciiLetter(s[pos])) pos++;
                }
                var unit = s.Substring(unitStart, pos - unitStart);
                double.TryParse(numStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedNum);
                tokens.Add(new ValTok(ValTokKind.Number, numStr + unit, parsedNum, unit, precededBySpace, PeekWs(s, pos)));
                continue;
            }
            if (IsAsciiLetter(c) || c == '_')
            {
                var start = pos++;
                while (pos < len && IsIdentChar(s[pos])) pos++;
                tokens.Add(new ValTok(ValTokKind.Ident, s.Substring(start, pos - start), 0, string.Empty, precededBySpace, PeekWs(s, pos)));
                continue;
            }

            tokens.Add(new ValTok(ValTokKind.Other, s.Substring(pos, 1), 0, string.Empty, precededBySpace, PeekWs(s, pos + 1)));
            pos++;
        }

        tokens.Add(new ValTok(ValTokKind.End, string.Empty, 0, string.Empty, false, false));
        return tokens;
    }

    // =========================================================================
    // 5. Selector Nesting & Helper Math
    // =========================================================================

    internal static string ResolveSelector(string parent, string child)
    {
        if (string.IsNullOrEmpty(parent)) return child;

        var rawParentParts = CssSelectorParser.SplitTopLevelComma(parent);
        var parentParts = new List<string>(rawParentParts.Count);
        for (var i = 0; i < rawParentParts.Count; i++)
        {
            var p = rawParentParts[i].Trim();
            if (p.Length > 0) parentParts.Add(p);
        }
        if (parentParts.Count == 0) return child;

        var rawChildParts = CssSelectorParser.SplitTopLevelComma(child);
        var parsedChildren = new List<(string Selector, List<int> AmpPositions)>(rawChildParts.Count);
        for (var j = 0; j < rawChildParts.Count; j++)
        {
            var c = rawChildParts[j].Trim();
            if (c.Length > 0)
            {
                parsedChildren.Add((c, FindUnquotedAmpersands(c)));
            }
        }

        const int maxExpandedSelectors = 256;
        var combined = new List<string>(parentParts.Count * parsedChildren.Count);

        for (var i = 0; i < parentParts.Count; i++)
        {
            var p0 = parentParts[i];
            for (var j = 0; j < parsedChildren.Count; j++)
            {
                if (combined.Count >= maxExpandedSelectors) break;
                var (c, ampPositions) = parsedChildren[j];

                if (ampPositions.Count == 0)
                {
                    combined.Add(p0 + " " + c);
                }
                else if (ampPositions.Count == 1)
                {
                    var idx = ampPositions[0];
                    var sbSingle = new StringBuilder(c.Length - 1 + p0.Length);
                    sbSingle.Append(c, 0, idx);
                    sbSingle.Append(p0);
                    sbSingle.Append(c, idx + 1, c.Length - idx - 1);
                    combined.Add(sbSingle.ToString());
                }
                else
                {
                    // Fix the first '&' to p0 and independently Cartesian-expand all remaining unquoted '&' occurrences
                    var firstEnd = ampPositions[1];
                    var sbFirst = new StringBuilder(firstEnd - 1 + p0.Length);
                    sbFirst.Append(c, 0, ampPositions[0]);
                    sbFirst.Append(p0);
                    sbFirst.Append(c, ampPositions[0] + 1, firstEnd - ampPositions[0] - 1);
                    var expanded = new List<string>(1) { sbFirst.ToString() };

                    for (var a = 1; a < ampPositions.Count; a++)
                    {
                        var segStart = ampPositions[a] + 1;
                        var segEnd = a + 1 < ampPositions.Count ? ampPositions[a + 1] : c.Length;
                        var suffix = c.Substring(segStart, segEnd - segStart);

                        var next = new List<string>(Math.Min(maxExpandedSelectors, expanded.Count * parentParts.Count));
                        for (var e = 0; e < expanded.Count; e++)
                        {
                            for (var p = 0; p < parentParts.Count; p++)
                            {
                                if (next.Count >= maxExpandedSelectors) break;
                                next.Add(expanded[e] + parentParts[p] + suffix);
                            }
                            if (next.Count >= maxExpandedSelectors) break;
                        }
                        expanded = next;
                    }

                    for (var e = 0; e < expanded.Count && combined.Count < maxExpandedSelectors; e++)
                    {
                        combined.Add(expanded[e]);
                    }
                }
            }
        }

        return string.Join(", ", combined);
    }

    private static List<int> FindUnquotedAmpersands(string selector)
    {
        var positions = new List<int>();
        var quote = '\0';
        for (var i = 0; i < selector.Length; i++)
        {
            var ch = selector[i];
            if (quote != '\0')
            {
                if (ch == '\\' && i + 1 < selector.Length) { i++; continue; }
                if (ch == quote) quote = '\0';
                continue;
            }
            if (ch == '"' || ch == '\'')
            {
                quote = ch;
                continue;
            }
            if (ch == '&')
            {
                positions.Add(i);
            }
        }
        return positions;
    }

    private static bool IsCompatibleDynamicUnit(string unit)
        => string.IsNullOrEmpty(unit) || string.Equals(unit, "px", StringComparison.OrdinalIgnoreCase);

    private static string WrapCompoundCSharpOperand(string expr)
    {
        var trimmed = expr.Trim();
        if (trimmed.Length == 0) return trimmed;

        // Already wrapped in balanced outer parentheses (e.g. "(token.PaddingSM * 2f)")
        if (trimmed[0] == '(' && trimmed[trimmed.Length - 1] == ')')
        {
            var pos = 0;
            if (WowUiLexer.TrySkipBalancedParens(trimmed, ref pos, trimmed.Length) && pos == trimmed.Length)
            {
                return trimmed;
            }
        }

        // Simple identifier / member chain (e.g. "token.PaddingSM") needs no extra parens
        var isSimple = true;
        for (var i = 0; i < trimmed.Length; i++)
        {
            var c = trimmed[i];
            if (!(IsAsciiLetter(c) || IsAsciiDigit(c) || c == '_' || c == '.'))
            {
                isSimple = false;
                break;
            }
        }

        return isSimple ? trimmed : "(" + trimmed + ")";
    }

    private static void MixRgba(
        byte ar, byte ag, byte ab, byte aa,
        byte br, byte bg, byte bb, byte ba,
        double ratio,
        out byte r, out byte g, out byte b, out byte a)
    {
        // Match FastColor.Mix single-precision float arithmetic so compile-time folding matches runtime exactly
        var t = (float)Clamp01(ratio);
        var inv = 1f - t;
        r = ClampByte(Math.Round((double)(ar * inv + br * t), MidpointRounding.AwayFromZero));
        g = ClampByte(Math.Round((double)(ag * inv + bg * t), MidpointRounding.AwayFromZero));
        b = ClampByte(Math.Round((double)(ab * inv + bb * t), MidpointRounding.AwayFromZero));
        a = ClampByte(Math.Round((double)(aa * inv + ba * t), MidpointRounding.AwayFromZero));
    }

    private static double Clamp01(double v) => v < 0.0 ? 0.0 : (v > 1.0 ? 1.0 : v);

    private static byte ClampByte(double v) => v <= 0.0 ? (byte)0 : (v >= 255.0 ? (byte)255 : (byte)v);

    private static string FormatHexColor(byte r, byte g, byte b, byte a)
        => a == 255
            ? string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", r, g, b)
            : string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}{3:X2}", r, g, b, a);

    private static string FormatColorCtor(byte r, byte g, byte b, byte a)
        => string.Format(CultureInfo.InvariantCulture, "new ColorRgba({0}, {1}, {2}, {3})", r, g, b, a);

    private static string FormatFloatLiteral(double value)
    {
        var rounded = Math.Round(value, 6);
        if (rounded == 0.0) rounded = 0.0;
        return rounded.ToString("0.######", CultureInfo.InvariantCulture) + "f";
    }

    private static string FormatNumber(double value)
    {
        var rounded = Math.Round(value, 4);
        if (rounded == 0.0) rounded = 0.0;
        return rounded.ToString("0.####", CultureInfo.InvariantCulture);
    }

    private static bool IsDirectSingleBraceExpression(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.Length < 2 || trimmed[0] != '{' || trimmed[trimmed.Length - 1] != '}') return false;
        var pos = 0;
        return WowUiLexer.TrySkipBalancedBraces(trimmed, ref pos, trimmed.Length) && pos == trimmed.Length;
    }

    private static bool PeekWs(string s, int pos) => pos < s.Length && char.IsWhiteSpace(s[pos]);
    private static bool IsAsciiLetter(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
    private static bool IsAsciiDigit(char c) => c >= '0' && c <= '9';
    private static bool IsHexChar(char c) => IsAsciiDigit(c) || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
    private static bool IsIdentChar(char c) => IsAsciiLetter(c) || IsAsciiDigit(c) || c == '-' || c == '_';
    private static bool IsPropertyNameChar(char c) => IsAsciiLetter(c) || IsAsciiDigit(c) || c == '-' || c == '_';
    private static bool IsLessIdentChar(char c) => IsAsciiLetter(c) || IsAsciiDigit(c) || c == '-' || c == '_';

    private static bool IsValidLessIdent(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        if (!(IsAsciiLetter(name[0]) || name[0] == '_' || name[0] == '-')) return false;
        for (var i = 1; i < name.Length; i++)
        {
            if (!IsLessIdentChar(name[i])) return false;
        }
        return true;
    }
}
