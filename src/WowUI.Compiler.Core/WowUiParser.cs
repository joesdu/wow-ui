using System;
using System.Collections.Generic;
using System.Text;

namespace WowUI.Compiler.Core;

/// <summary>
/// Formal positioned recursive-descent parser for <c>.wowui</c> single-file components.
/// Shared by <c>WowUI.Compiler</c> (Roslyn source generator, <c>netstandard2.0</c>),
/// <c>WowUI.LanguageServer</c>, and <c>WowUI.HotReload</c> (<c>net11.0</c>).
/// Produces a full typed AST (<see cref="WowUiDocument"/>), compiles <c>&lt;style lang="less"&gt;</c>
/// via <see cref="LessCompiler"/>, and performs multi-diagnostic error recovery with exact UTF-16
/// <see cref="WowSourceSpan"/> tracking.
/// </summary>
public static class WowUiParser
{
    public static WowUiDocument Parse(string filePath, string source)
    {
        source ??= string.Empty;
        filePath ??= string.Empty;

        var componentName = ExtractComponentName(filePath);
        var doc = new WowUiDocument(filePath, componentName)
        {
            SourceLength = source.Length
        };

        var lineMap = new SourceLineMap(source);

        if (string.IsNullOrWhiteSpace(source))
        {
            doc.Diagnostics.Add(new WowDiagnostic(
                "WOW001",
                "Empty .wowui component file.",
                WowDiagnosticSeverity.Warning,
                lineMap.GetSpan(0, source.Length)));
            return doc;
        }

        WowUiLexer.ScanTopLevel(source, lineMap, out var directives, out var sections, doc.Diagnostics);
        ParseDirectives(source, directives, lineMap, doc);

        WowSectionSlice? scriptSection = null;
        WowSectionSlice? templateSection = null;
        WowSectionSlice? styleSection = null;

        for (var i = 0; i < sections.Count; i++)
        {
            var s = sections[i];
            if (string.Equals(s.TagName, "script", StringComparison.OrdinalIgnoreCase) && scriptSection is null)
            {
                scriptSection = s;
            }
            else if (string.Equals(s.TagName, "template", StringComparison.OrdinalIgnoreCase) && templateSection is null)
            {
                templateSection = s;
            }
            else if (string.Equals(s.TagName, "style", StringComparison.OrdinalIgnoreCase) && styleSection is null)
            {
                styleSection = s;
            }
        }

        if (scriptSection != null)
        {
            doc.ScriptCode = scriptSection.Content;
            doc.ScriptStartLine = scriptSection.ContentSpan.StartLine;
            doc.ScriptSpan = scriptSection.ContentSpan;
        }

        if (templateSection is null)
        {
            var firstLineEnd = WowUiLexer.FindLineEnd(source, 0);
            doc.Diagnostics.Add(new WowDiagnostic(
                "WOW002",
                "Missing <template> section in .wowui file.",
                WowDiagnosticSeverity.Error,
                lineMap.GetSpan(0, firstLineEnd)));
        }
        else
        {
            doc.TemplateRaw = templateSection.Content;
            doc.TemplateStartLine = templateSection.ContentSpan.StartLine;
            doc.TemplateSpan = templateSection.ContentSpan;

            var templateParser = new TemplateRecursiveParser(
                source,
                templateSection.ContentSpan.StartOffset,
                templateSection.ContentSpan.EndOffset,
                lineMap,
                doc.Diagnostics);

            var rootNodes = templateParser.ParseRoot();
            for (var i = 0; i < rootNodes.Count; i++)
            {
                var node = rootNodes[i];
                doc.TemplateRootNodes.Add(node);
                if (node is WowTemplateElement elem)
                {
                    if (doc.TemplateRoot is null)
                    {
                        doc.TemplateRoot = elem;
                    }
                    else
                    {
                        doc.Diagnostics.Add(new WowDiagnostic(
                            "WOW006",
                            "Template must have a single root element.",
                            WowDiagnosticSeverity.Warning,
                            elem.TagSpan));
                    }
                }
            }
        }

        if (styleSection != null)
        {
            ParseStyleSection(source, styleSection, lineMap, doc);
        }

        return doc;
    }

    private static string ExtractComponentName(string filePath)
    {
        var normalized = filePath.Replace('\\', '/');
        var slash = normalized.LastIndexOf('/');
        var fileName = slash >= 0 ? normalized.Substring(slash + 1) : normalized;
        var dot = fileName.IndexOf('.');
        var raw = dot > 0 ? fileName.Substring(0, dot) : fileName;
        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw)
        {
            if (char.IsLetterOrDigit(ch) || ch == '_') sb.Append(ch);
        }
        return sb.Length > 0 ? sb.ToString() : "AnonymousWowComponent";
    }

    // =========================================================================
    // 1. Top-Level Directives (@namespace, @using, @import, @param)
    // =========================================================================

    private static void ParseDirectives(
        string source,
        List<WowTopLevelDirectiveToken> directives,
        SourceLineMap lineMap,
        WowUiDocument doc)
    {
        for (var i = 0; i < directives.Count; i++)
        {
            var d = directives[i];
            if (string.Equals(d.Keyword, "@namespace", StringComparison.Ordinal))
            {
                var ns = d.Body.Trim().TrimEnd(';').Trim();
                if (ns.Length == 0 || !IsValidQualifiedIdentifier(ns))
                {
                    doc.Diagnostics.Add(new WowDiagnostic(
                        "WOW003",
                        $"Invalid @namespace directive syntax: '{d.Keyword} {d.Body}'.",
                        WowDiagnosticSeverity.Error,
                        d.Span));
                }
                else
                {
                    doc.Namespace = ns;
                    doc.NamespaceSpan = lineMap.GetTrimmedSpan(source, d.BodyOffset, d.BodyLength);
                }
            }
            else if (string.Equals(d.Keyword, "@using", StringComparison.Ordinal))
            {
                var u = d.Body.Trim().TrimEnd(';').Trim();
                if (u.Length == 0)
                {
                    doc.Diagnostics.Add(new WowDiagnostic(
                        "WOW003",
                        "Invalid @using directive: expected a C# namespace or alias.",
                        WowDiagnosticSeverity.Error,
                        d.Span));
                }
                else
                {
                    doc.Usings.Add(u);
                }
            }
            else if (string.Equals(d.Keyword, "@import", StringComparison.Ordinal))
            {
                ParseImportDirective(source, d, lineMap, doc);
            }
            else if (string.Equals(d.Keyword, "@param", StringComparison.Ordinal))
            {
                ParseParamDirective(source, d, lineMap, doc);
            }
            else if (string.Equals(d.Keyword, "@inherits", StringComparison.Ordinal))
            {
                ParseInheritsDirective(source, d, lineMap, doc);
            }
            else if (string.Equals(d.Keyword, "@typeparam", StringComparison.Ordinal))
            {
                ParseTypeParamDirective(source, d, lineMap, doc);
            }
            else if (string.Equals(d.Keyword, "@codebehind", StringComparison.Ordinal))
            {
                doc.CodeBehindHooks = true;
            }
            else if (string.Equals(d.Keyword, "@stylekey", StringComparison.Ordinal))
            {
                var rawKey = d.Body.Trim().TrimEnd(';').Trim();
                if (rawKey.Length >= 2 && rawKey[0] == '"' && rawKey[rawKey.Length - 1] == '"')
                {
                    rawKey = rawKey.Substring(1, rawKey.Length - 2);
                }
                if (rawKey.Length == 0)
                {
                    doc.Diagnostics.Add(new WowDiagnostic(
                        "WOW003",
                        "Invalid @stylekey directive: expected a non-empty style key string.",
                        WowDiagnosticSeverity.Error,
                        d.Span));
                }
                else
                {
                    doc.StyleKeyName = rawKey;
                }
            }
        }
    }

    private static void ParseInheritsDirective(
        string source,
        WowTopLevelDirectiveToken d,
        SourceLineMap lineMap,
        WowUiDocument doc)
    {
        var bodyEnd = d.BodyOffset + d.BodyLength;
        while (bodyEnd > d.BodyOffset && (source[bodyEnd - 1] == ';' || char.IsWhiteSpace(source[bodyEnd - 1])))
        {
            bodyEnd--;
        }

        var body = bodyEnd > d.BodyOffset
            ? source.Substring(d.BodyOffset, bodyEnd - d.BodyOffset).Trim()
            : string.Empty;

        if (body.Length == 0 || !IsValidTypeExpression(body))
        {
            doc.Diagnostics.Add(new WowDiagnostic(
                "WOW003",
                $"Invalid @inherits directive syntax: '{d.Keyword} {d.Body}'. Expected a valid C# base type.",
                WowDiagnosticSeverity.Error,
                d.Span));
            return;
        }

        doc.BaseType = body;
        doc.BaseTypeSpan = lineMap.GetTrimmedSpan(source, d.BodyOffset, bodyEnd - d.BodyOffset);
    }

    private static void ParseTypeParamDirective(
        string source,
        WowTopLevelDirectiveToken d,
        SourceLineMap lineMap,
        WowUiDocument doc)
    {
        var bodyEnd = d.BodyOffset + d.BodyLength;
        while (bodyEnd > d.BodyOffset && (source[bodyEnd - 1] == ';' || char.IsWhiteSpace(source[bodyEnd - 1])))
        {
            bodyEnd--;
        }

        var body = bodyEnd > d.BodyOffset
            ? source.Substring(d.BodyOffset, bodyEnd - d.BodyOffset).Trim()
            : string.Empty;

        if (body.Length == 0)
        {
            doc.Diagnostics.Add(new WowDiagnostic(
                "WOW003",
                "Invalid @typeparam directive. Expected '@typeparam T [where T : ...]'.",
                WowDiagnosticSeverity.Error,
                d.Span));
            return;
        }

        var wsIdx = -1;
        for (var i = 0; i < body.Length; i++)
        {
            if (char.IsWhiteSpace(body[i]))
            {
                wsIdx = i;
                break;
            }
        }

        string name;
        string? constraint = null;
        if (wsIdx < 0)
        {
            name = body;
        }
        else
        {
            name = body.Substring(0, wsIdx).Trim();
            var rest = body.Substring(wsIdx + 1).Trim();
            if (rest.Length > 0)
            {
                if (!rest.StartsWith("where ", StringComparison.Ordinal) &&
                    !rest.StartsWith("where\t", StringComparison.Ordinal))
                {
                    doc.Diagnostics.Add(new WowDiagnostic(
                        "WOW003",
                        $"Invalid @typeparam constraint syntax: '@typeparam {body}'. Expected 'where {name} : ...'.",
                        WowDiagnosticSeverity.Error,
                        d.Span));
                    return;
                }
                constraint = rest;
            }
        }

        if (!IsValidSimpleIdentifier(name))
        {
            doc.Diagnostics.Add(new WowDiagnostic(
                "WOW003",
                $"Invalid @typeparam identifier '{name}'.",
                WowDiagnosticSeverity.Error,
                d.Span));
            return;
        }

        doc.TypeParams.Add(new WowTypeParamDirective(name, constraint, d.Span.StartLine, d.Span));
    }

    private static void ParseImportDirective(
        string source,
        WowTopLevelDirectiveToken d,
        SourceLineMap lineMap,
        WowUiDocument doc)
    {
        var bodyEnd = d.BodyOffset + d.BodyLength;
        while (bodyEnd > d.BodyOffset && (source[bodyEnd - 1] == ';' || char.IsWhiteSpace(source[bodyEnd - 1])))
        {
            bodyEnd--;
        }

        var body = bodyEnd > d.BodyOffset
            ? source.Substring(d.BodyOffset, bodyEnd - d.BodyOffset).Trim()
            : string.Empty;

        if (body.Length == 0)
        {
            doc.Diagnostics.Add(new WowDiagnostic(
                "WOW003",
                "Invalid @import directive. Expected '@import Namespace' or '@import Alias = Namespace.Type'.",
                WowDiagnosticSeverity.Error,
                d.Span));
            return;
        }

        var eq = body.IndexOf('=');
        if (eq >= 0)
        {
            var alias = body.Substring(0, eq).Trim();
            var target = body.Substring(eq + 1).Trim();
            if (!IsValidSimpleIdentifier(alias) || !IsValidTypeExpression(target))
            {
                doc.Diagnostics.Add(new WowDiagnostic(
                    "WOW003",
                    $"Invalid @import alias syntax: '@import {body}'. Expected '@import Alias = Namespace.Type'.",
                    WowDiagnosticSeverity.Error,
                    d.Span));
                return;
            }

            var eqAbs = source.IndexOf('=', d.BodyOffset);
            var targetSpan = eqAbs >= 0 && eqAbs + 1 <= bodyEnd
                ? lineMap.GetTrimmedSpan(source, eqAbs + 1, bodyEnd - (eqAbs + 1))
                : d.Span;

            doc.Imports.Add(new WowImportDirective(alias, target, d.Span.StartLine, d.Span, targetSpan));
        }
        else
        {
            if (!IsValidQualifiedIdentifier(body))
            {
                doc.Diagnostics.Add(new WowDiagnostic(
                    "WOW003",
                    $"Invalid @import target: '@import {body}'. Expected a valid C# namespace or type name.",
                    WowDiagnosticSeverity.Error,
                    d.Span));
                return;
            }

            var targetSpan = lineMap.GetTrimmedSpan(source, d.BodyOffset, bodyEnd - d.BodyOffset);
            doc.Imports.Add(new WowImportDirective(null, body, d.Span.StartLine, d.Span, targetSpan));
        }
    }

    private static void ParseParamDirective(
        string source,
        WowTopLevelDirectiveToken d,
        SourceLineMap lineMap,
        WowUiDocument doc)
    {
        var bodyOffset = d.BodyOffset;
        var bodyEnd = d.BodyOffset + d.BodyLength;
        while (bodyEnd > bodyOffset && source[bodyEnd - 1] == ';') bodyEnd--;

        var bodyRaw = bodyEnd > bodyOffset
            ? source.Substring(bodyOffset, bodyEnd - bodyOffset)
            : string.Empty;

        string? defaultExpr = null;
        var defaultSpan = WowSourceSpan.Empty;
        var eq = FindTopLevelEquals(bodyRaw);
        string declPart;

        if (eq > 0)
        {
            var exprAbsStart = bodyOffset + eq + 1;
            var exprRawLen = bodyEnd - exprAbsStart;
            defaultSpan = lineMap.GetTrimmedSpan(source, exprAbsStart, exprRawLen);
            defaultExpr = source.Substring(defaultSpan.StartOffset, defaultSpan.Length);
            declPart = bodyRaw.Substring(0, eq).Trim();
        }
        else
        {
            declPart = bodyRaw.Trim();
        }

        if (TrySplitTypeAndName(declPart, out var typeName, out var propName))
        {
            doc.Params.Add(new WowParamDirective(typeName, propName, defaultExpr, d.Span.StartLine, defaultSpan, d.Span));
        }
        else
        {
            var rawLine = source.Substring(d.Span.StartOffset, d.Span.Length);
            doc.Diagnostics.Add(new WowDiagnostic(
                "WOW003",
                $"Invalid @param directive syntax: '{rawLine}'. Expected '@param Type Name [= default]'.",
                WowDiagnosticSeverity.Error,
                d.Span));
        }
    }

    private static int FindTopLevelEquals(string text)
    {
        var angle = 0;
        var paren = 0;
        var bracket = 0;
        var quote = '\0';
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quote != '\0')
            {
                if (c == '\\' && i + 1 < text.Length) { i++; continue; }
                if (c == quote) quote = '\0';
                continue;
            }
            if (c == '"' || c == '\'') quote = c;
            else if (c == '<') angle++;
            else if (c == '>' && angle > 0) angle--;
            else if (c == '(') paren++;
            else if (c == ')' && paren > 0) paren--;
            else if (c == '[') bracket++;
            else if (c == ']' && bracket > 0) bracket--;
            else if (c == '=' && angle == 0 && paren == 0 && bracket == 0) return i;
        }
        return -1;
    }

    private static bool TrySplitTypeAndName(string declPart, out string typeName, out string propName)
    {
        typeName = string.Empty;
        propName = string.Empty;
        if (string.IsNullOrWhiteSpace(declPart)) return false;

        // Property name is the final identifier token after whitespace at top-level generic depth 0
        var lastSpace = -1;
        var angle = 0;
        var paren = 0;
        var bracket = 0;
        for (var i = 0; i < declPart.Length; i++)
        {
            var c = declPart[i];
            if (c == '<') angle++;
            else if (c == '>' && angle > 0) angle--;
            else if (c == '(') paren++;
            else if (c == ')' && paren > 0) paren--;
            else if (c == '[') bracket++;
            else if (c == ']' && bracket > 0) bracket--;
            else if (char.IsWhiteSpace(c) && angle == 0 && paren == 0 && bracket == 0)
            {
                lastSpace = i;
            }
        }

        if (lastSpace <= 0) return false;
        typeName = declPart.Substring(0, lastSpace).Trim();
        propName = declPart.Substring(lastSpace + 1).Trim();
        return typeName.Length > 0 && IsValidSimpleIdentifier(propName);
    }

    // =========================================================================
    // 2. Style Section Header + CSS/LESS Compilation + Selector Validation
    // =========================================================================

    private static void ParseStyleSection(
        string source,
        WowSectionSlice styleSection,
        SourceLineMap lineMap,
        WowUiDocument doc)
    {
        doc.StyleRaw = styleSection.Content;
        doc.StyleStartLine = styleSection.ContentSpan.StartLine;
        doc.StyleSpan = styleSection.ContentSpan;

        var scoped = false;
        var tokenType = "AliasToken";
        var lang = "css";

        for (var i = 0; i < styleSection.Attributes.Count; i++)
        {
            var attr = styleSection.Attributes[i];
            if (string.Equals(attr.Name, "scoped", StringComparison.OrdinalIgnoreCase))
            {
                scoped = true;
            }
            else if (string.Equals(attr.Name, "token", StringComparison.OrdinalIgnoreCase) && attr.HasValue)
            {
                var rawToken = attr.Value ?? string.Empty;
                var trimmedToken = rawToken.Trim();
                if (trimmedToken.Length == 0 || !IsValidQualifiedIdentifier(trimmedToken))
                {
                    doc.Diagnostics.Add(new WowDiagnostic(
                        "WOW010",
                        $"Invalid <style token=\"{rawToken}\"> type name. Expected a valid C# type identifier (e.g. AliasToken or ButtonToken).",
                        WowDiagnosticSeverity.Error,
                        attr.Span));
                    tokenType = "AliasToken";
                }
                else
                {
                    tokenType = trimmedToken;
                }
            }
            else if (string.Equals(attr.Name, "lang", StringComparison.OrdinalIgnoreCase) && attr.HasValue)
            {
                var rawLang = (attr.Value ?? string.Empty).Trim().ToLowerInvariant();
                if (rawLang == "css" || rawLang == "less")
                {
                    lang = rawLang;
                }
                else
                {
                    doc.Diagnostics.Add(new WowDiagnostic(
                        "WOW010",
                        $"Unsupported <style lang=\"{attr.Value}\">. Expected \"css\" or \"less\".",
                        WowDiagnosticSeverity.Error,
                        attr.Span));
                    lang = "css";
                }
            }
        }

        doc.StyleScoped = scoped;
        doc.StyleTokenType = tokenType;
        doc.StyleLang = lang;

        LessCompiler.Compile(
            source,
            styleSection.Content,
            styleSection.ContentSpan.StartOffset,
            isLess: lang == "less",
            lineMap,
            doc.CssRules,
            doc.Diagnostics);

        ValidateCssSelectors(doc.CssRules, doc.Diagnostics);
        CssPropertyCatalog.ValidateDeclarations(doc.CssRules, doc.Diagnostics);
    }

    private static void ValidateCssSelectors(List<WowCssRule> rules, List<WowDiagnostic> diagnostics)
    {
        for (var i = 0; i < rules.Count; i++)
        {
            var rule = rules[i];
            if (rule.Declarations.Count == 0) continue;

            if (!CssSelectorParser.TryParseSelectorList(rule.Selector, out var parsed, out var err))
            {
                diagnostics.Add(new WowDiagnostic(
                    "WOW009",
                    $"Invalid CSS selector '{rule.Selector}': {err}",
                    WowDiagnosticSeverity.Error,
                    rule.SelectorSpan));
                continue;
            }

            for (var s = 0; s < parsed.Count; s++)
            {
                var segments = parsed[s].Segments;
                for (var j = 0; j < segments.Count; j++)
                {
                    var seg = segments[j];
                    for (var p = 0; p < seg.PseudoClasses.Count; p++)
                    {
                        var pseudo = seg.PseudoClasses[p];
                        if (!IsSupportedPseudoClass(pseudo))
                        {
                            diagnostics.Add(new WowDiagnostic(
                                "WOW009",
                                $"Unsupported pseudo-class ':{pseudo}' in selector '{rule.Selector}'.",
                                WowDiagnosticSeverity.Warning,
                                rule.SelectorSpan));
                        }
                    }

                    for (var a = 0; a < seg.Attributes.Count; a++)
                    {
                        var attrName = seg.Attributes[a].Name;
                        if (!attrName.StartsWith("data-", StringComparison.Ordinal))
                        {
                            diagnostics.Add(new WowDiagnostic(
                                "WOW009",
                                $"Only [data-*] attribute selectors are supported; found '[{attrName}]' in '{rule.Selector}'.",
                                WowDiagnosticSeverity.Warning,
                                rule.SelectorSpan));
                        }
                    }
                }
            }
        }
    }

    private static bool IsSupportedPseudoClass(string pseudo)
        => pseudo == "hover" ||
           pseudo == "active" ||
           pseudo == "focus" ||
           pseudo == "focus-visible" ||
           pseudo == "disabled" ||
           pseudo == "checked" ||
           pseudo == "selected" ||
           pseudo == "loading";

    // =========================================================================
    // 3. Recursive-Descent Template AST Parser with Ancestor-Unwind Recovery
    // =========================================================================

    private sealed class TemplateRecursiveParser
    {
        private readonly string _source;
        private readonly int _end;
        private readonly SourceLineMap _lineMap;
        private readonly List<WowDiagnostic> _diagnostics;
        private readonly List<string> _openElementStack = new List<string>();
        private int _pos;

        public TemplateRecursiveParser(
            string source,
            int start,
            int end,
            SourceLineMap lineMap,
            List<WowDiagnostic> diagnostics)
        {
            _source = source;
            _pos = start;
            _end = end;
            _lineMap = lineMap;
            _diagnostics = diagnostics;
        }

        public List<WowTemplateNode> ParseRoot()
        {
            return ParseNodeList(stopOnCloseBrace: false, stopOnSwitchArm: false, currentElementTag: null, out _);
        }

        private List<WowTemplateNode> ParseNodeList(
            bool stopOnCloseBrace,
            bool stopOnSwitchArm,
            string? currentElementTag,
            out WowSourceSpan matchedCloseTagSpan)
        {
            matchedCloseTagSpan = WowSourceSpan.Empty;
            var nodes = new List<WowTemplateNode>();

            while (_pos < _end)
            {
                var wsStart = _pos;
                SkipWhitespaceAndHtmlComments();
                var hadLeadingWs = _pos > wsStart;
                if (_pos >= _end) break;

                var c = _source[_pos];

                // Terminate control-flow block on '}' when directly at block level (not inside an element's text)
                if (stopOnCloseBrace && currentElementTag is null && c == '}')
                {
                    break;
                }

                // Terminate @case / @default body when encountering the next @case, @default, or '}'
                if (stopOnSwitchArm && currentElementTag is null)
                {
                    if (c == '}') break;
                    if (c == '@' && WowUiLexer.TryPeekControlKeyword(_source, _pos, _end, out var armKw, out _) &&
                        (armKw == "@case" || armKw == "@default"))
                    {
                        break;
                    }
                }

                // Closing tag '</...>'
                if (c == '<' && _pos + 1 < _end && _source[_pos + 1] == '/')
                {
                    var closeStart = _pos;
                    var gt = FindTagClose(_pos + 2);
                    if (gt < 0)
                    {
                        var eol = Math.Min(_end, WowUiLexer.FindLineEnd(_source, closeStart));
                        _diagnostics.Add(new WowDiagnostic(
                            "WOW004",
                            "Unclosed closing template tag.",
                            WowDiagnosticSeverity.Error,
                            _lineMap.GetSpan(closeStart, Math.Max(1, eol - closeStart))));
                        _pos = _end;
                        break;
                    }

                    var closeSpan = _lineMap.GetSpan(closeStart, gt - closeStart + 1);
                    var closingName = _source.Substring(closeStart + 2, gt - (closeStart + 2)).Trim();

                    if (currentElementTag != null &&
                        string.Equals(currentElementTag, closingName, StringComparison.OrdinalIgnoreCase))
                    {
                        _pos = gt + 1;
                        matchedCloseTagSpan = closeSpan;
                        return nodes;
                    }

                    // Ancestor-unwind error recovery: if closingName matches an outer open element,
                    // leave _pos on '</ancestor>' so the current element reports WOW007 and the ancestor closes cleanly!
                    if (currentElementTag != null && IsOpenAncestor(closingName))
                    {
                        return nodes;
                    }

                    // Stray mismatched closing tag: emit WOW005 and consume it to recover!
                    _pos = gt + 1;
                    _diagnostics.Add(new WowDiagnostic(
                        "WOW005",
                        $"Mismatched closing tag '</{closingName}>'.",
                        WowDiagnosticSeverity.Error,
                        closeSpan));
                    continue;
                }

                // Opening tag '<Tag ...>'
                if (c == '<')
                {
                    var node = ParseElementOrSlot();
                    if (node != null) nodes.Add(node);
                    continue;
                }

                // Control-flow directives (@if, @for, @switch, stray @else/@case/@default)
                if (c == '@' && WowUiLexer.TryPeekControlKeyword(_source, _pos, _end, out var kw, out var kwEnd))
                {
                    if (kw == "@if")
                    {
                        nodes.Add(ParseIfNode());
                        continue;
                    }
                    if (kw == "@for")
                    {
                        nodes.Add(ParseForNode());
                        continue;
                    }
                    if (kw == "@switch")
                    {
                        nodes.Add(ParseSwitchNode());
                        continue;
                    }

                    // Stray @else / @case / @default outside its parent construct
                    _diagnostics.Add(new WowDiagnostic(
                        "WOW016",
                        $"Unexpected '{kw}' directive without matching parent control-flow block.",
                        WowDiagnosticSeverity.Error,
                        _lineMap.GetSpan(_pos, kwEnd - _pos)));
                    _pos = kwEnd;
                    continue;
                }

                // Embedded C# interpolation '{expr}'
                if (c == '{')
                {
                    var interp = ParseInterpolationNode();
                    if (interp != null) nodes.Add(interp);
                    continue;
                }

                // Literal text run (preserve single leading space if preceded by a sibling node like '{a} {b}')
                var textStart = hadLeadingWs && nodes.Count > 0 ? wsStart : _pos;
                var textNode = ParseTextNode(textStart, stopOnCloseBrace && currentElementTag is null);
                if (textNode != null) nodes.Add(textNode);
            }

            return nodes;
        }

        private WowTemplateNode? ParseElementOrSlot()
        {
            var tagStart = _pos;
            _pos++; // consume '<'

            // Read tag name
            while (_pos < _end && char.IsWhiteSpace(_source[_pos])) _pos++;
            var nameStart = _pos;
            while (_pos < _end && IsTagNameChar(_source[_pos])) _pos++;

            if (_pos == nameStart)
            {
                var eol = Math.Min(_end, WowUiLexer.FindLineEnd(_source, tagStart));
                _diagnostics.Add(new WowDiagnostic(
                    "WOW004",
                    "Invalid or unclosed template tag.",
                    WowDiagnosticSeverity.Error,
                    _lineMap.GetSpan(tagStart, Math.Max(1, eol - tagStart))));
                if (_pos < _end) _pos++;
                return null;
            }

            var tagName = _source.Substring(nameStart, _pos - nameStart);
            var attributes = new List<WowTemplateAttributeNode>();
            var isSelfClosing = false;
            var closed = false;

            while (_pos < _end)
            {
                while (_pos < _end && char.IsWhiteSpace(_source[_pos])) _pos++;
                if (_pos >= _end) break;

                if (_source[_pos] == '>')
                {
                    _pos++;
                    closed = true;
                    break;
                }

                if (_source[_pos] == '/' && _pos + 1 < _end && _source[_pos + 1] == '>')
                {
                    _pos += 2;
                    isSelfClosing = true;
                    closed = true;
                    break;
                }

                // Recover if another '<' starts a new tag before this one closed
                if (_source[_pos] == '<')
                {
                    break;
                }

                var attr = ParseAttribute();
                if (attr != null)
                {
                    attributes.Add(attr);
                }
                else
                {
                    // Guard against infinite loop on unexpected char
                    if (_pos < _end && _source[_pos] != '>' && _source[_pos] != '<') _pos++;
                }
            }

            if (!closed)
            {
                var eol = Math.Min(_end, WowUiLexer.FindLineEnd(_source, tagStart));
                var len = Math.Max(1, eol - tagStart);
                _diagnostics.Add(new WowDiagnostic(
                    "WOW004",
                    "Unclosed template tag.",
                    WowDiagnosticSeverity.Error,
                    _lineMap.GetSpan(tagStart, len)));
                // Advance past broken tag line for recovery
                _pos = Math.Max(_pos, eol);
                return null;
            }

            var tagSpan = _lineMap.GetSpan(tagStart, _pos - tagStart);

            // <slot /> or <slot name="header">Fallback</slot>
            if (string.Equals(tagName, "slot", StringComparison.Ordinal))
            {
                string? slotName = null;
                var slotNameSpan = WowSourceSpan.Empty;
                for (var i = 0; i < attributes.Count; i++)
                {
                    if (string.Equals(attributes[i].Name, "name", StringComparison.OrdinalIgnoreCase))
                    {
                        slotName = attributes[i].Value;
                        slotNameSpan = attributes[i].ValueSpan;
                        break;
                    }
                }

                var slotNode = new WowSlotNode(slotName, slotNameSpan, tagSpan);
                if (!isSelfClosing)
                {
                    _openElementStack.Add("slot");
                    var fallback = ParseNodeList(stopOnCloseBrace: false, stopOnSwitchArm: false, currentElementTag: "slot", out var closeSpan);
                    _openElementStack.RemoveAt(_openElementStack.Count - 1);

                    for (var i = 0; i < fallback.Count; i++) slotNode.FallbackChildren.Add(fallback[i]);

                    if (closeSpan.IsEmpty)
                    {
                        _diagnostics.Add(new WowDiagnostic(
                            "WOW007",
                            "Unclosed element '<slot>'.",
                            WowDiagnosticSeverity.Error,
                            tagSpan));
                    }
                    else
                    {
                        slotNode.SetSpan(CombineSpans(tagSpan, closeSpan));
                    }
                }

                return slotNode;
            }

            var elem = new WowTemplateElement(tagName, tagSpan.StartLine, tagSpan)
            {
                IsSelfClosing = isSelfClosing
            };

            for (var i = 0; i < attributes.Count; i++)
            {
                var a = attributes[i];
                elem.AttributeNodes.Add(a);
                elem.Attributes[a.Name] = a.Value;
                elem.AttributeValueSpans[a.Name] = a.ValueSpan;
            }

            if (!isSelfClosing)
            {
                _openElementStack.Add(tagName);
                var children = ParseNodeList(stopOnCloseBrace: false, stopOnSwitchArm: false, currentElementTag: tagName, out var closeSpan);
                _openElementStack.RemoveAt(_openElementStack.Count - 1);

                PopulateElementChildren(elem, children);

                if (closeSpan.IsEmpty)
                {
                    _diagnostics.Add(new WowDiagnostic(
                        "WOW007",
                        $"Unclosed element '<{tagName}>'.",
                        WowDiagnosticSeverity.Error,
                        tagSpan));
                }
                else
                {
                    elem.UpdateFullSpan(closeSpan);
                }
            }

            return elem;
        }

        private WowTemplateAttributeNode? ParseAttribute()
        {
            var attrStart = _pos;
            while (_pos < _end && IsAttributeNameChar(_source[_pos])) _pos++;
            if (_pos == attrStart) return null;

            var name = _source.Substring(attrStart, _pos - attrStart);
            var nameSpan = _lineMap.GetSpan(attrStart, _pos - attrStart);

            var afterName = _pos;
            while (_pos < _end && char.IsWhiteSpace(_source[_pos])) _pos++;

            if (_pos < _end && _source[_pos] == '=')
            {
                _pos++; // consume '='
                while (_pos < _end && char.IsWhiteSpace(_source[_pos])) _pos++;

                if (_pos < _end && (_source[_pos] == '"' || _source[_pos] == '\''))
                {
                    var quote = _source[_pos++];
                    var valStart = _pos;
                    while (_pos < _end && _source[_pos] != quote)
                    {
                        if (_source[_pos] == '\\' && _pos + 1 < _end && _source[_pos + 1] == quote)
                        {
                            _pos += 2;
                            continue;
                        }
                        _pos++;
                    }
                    var valEnd = _pos;
                    if (_pos < _end && _source[_pos] == quote)
                    {
                        _pos++;
                    }
                    else
                    {
                        _diagnostics.Add(new WowDiagnostic(
                            "WOW004",
                            $"Unterminated string literal for attribute '{name}'.",
                            WowDiagnosticSeverity.Error,
                            _lineMap.GetSpan(attrStart, Math.Max(1, _pos - attrStart))));
                    }

                    var rawVal = _source.Substring(valStart, valEnd - valStart);
                    var valSpan = _lineMap.GetSpan(valStart, valEnd - valStart);
                    var fullSpan = _lineMap.GetSpan(attrStart, _pos - attrStart);
                    var kind = ClassifyAttribute(name, isExpression: false, isBooleanShorthand: false, out var target);
                    return new WowTemplateAttributeNode(name, nameSpan, rawVal, valSpan, fullSpan, kind, isExpression: false, isBooleanShorthand: false, target);
                }

                if (_pos < _end && _source[_pos] == '{')
                {
                    var braceStart = _pos;
                    if (!WowUiLexer.TrySkipBalancedBraces(_source, ref _pos, _end))
                    {
                        var eol = Math.Min(_end, WowUiLexer.FindLineEnd(_source, braceStart));
                        _diagnostics.Add(new WowDiagnostic(
                            "WOW004",
                            $"Unclosed '{{' expression for attribute '{name}'.",
                            WowDiagnosticSeverity.Error,
                            _lineMap.GetSpan(braceStart, Math.Max(1, eol - braceStart))));
                        _pos = eol;
                    }

                    var rawLen = _pos - braceStart;
                    var rawVal = _source.Substring(braceStart, rawLen);
                    var valSpan = _lineMap.GetUnwrappedBraceExpressionSpan(_source, braceStart, rawLen);
                    var fullSpan = _lineMap.GetSpan(attrStart, _pos - attrStart);
                    var kind = ClassifyAttribute(name, isExpression: true, isBooleanShorthand: false, out var target);
                    return new WowTemplateAttributeNode(name, nameSpan, rawVal, valSpan, fullSpan, kind, isExpression: true, isBooleanShorthand: false, target);
                }

                // Bare unquoted attribute value fallback
                var bareStart = _pos;
                while (_pos < _end && !char.IsWhiteSpace(_source[_pos]) && _source[_pos] != '>' && _source[_pos] != '/')
                {
                    _pos++;
                }
                var bareVal = _source.Substring(bareStart, _pos - bareStart);
                var bareSpan = _lineMap.GetSpan(bareStart, _pos - bareStart);
                var attrFullSpan = _lineMap.GetSpan(attrStart, _pos - attrStart);
                var bareKind = ClassifyAttribute(name, isExpression: false, isBooleanShorthand: false, out var bareTarget);
                return new WowTemplateAttributeNode(name, nameSpan, bareVal, bareSpan, attrFullSpan, bareKind, isExpression: false, isBooleanShorthand: false, bareTarget);
            }

            // Boolean shorthand attribute (e.g. <Button Disabled />)
            _pos = afterName;
            var boolKind = ClassifyAttribute(name, isExpression: false, isBooleanShorthand: true, out var boolTarget);
            return new WowTemplateAttributeNode(name, nameSpan, "true", nameSpan, nameSpan, boolKind, isExpression: false, isBooleanShorthand: true, boolTarget);
        }

        private static WowAttributeKind ClassifyAttribute(
            string name,
            bool isExpression,
            bool isBooleanShorthand,
            out string? bindingTarget)
        {
            bindingTarget = null;
            if (isBooleanShorthand) return WowAttributeKind.BooleanShorthand;

            if (name.StartsWith("class:", StringComparison.Ordinal))
            {
                bindingTarget = name.Substring("class:".Length);
                return WowAttributeKind.ClassBinding;
            }
            if (name.StartsWith("bind:", StringComparison.Ordinal))
            {
                bindingTarget = name.Substring("bind:".Length);
                return WowAttributeKind.Bind;
            }
            if (name.StartsWith("style:", StringComparison.Ordinal))
            {
                bindingTarget = name.Substring("style:".Length);
                return WowAttributeKind.StyleBinding;
            }
            if (name.StartsWith("state:", StringComparison.Ordinal))
            {
                bindingTarget = name.Substring("state:".Length);
                return WowAttributeKind.StateBinding;
            }
            if (string.Equals(name, "ref", StringComparison.Ordinal))
            {
                return WowAttributeKind.Ref;
            }
            if (string.Equals(name, "command", StringComparison.OrdinalIgnoreCase))
            {
                return WowAttributeKind.Command;
            }
            if (string.Equals(name, "slot", StringComparison.Ordinal))
            {
                return WowAttributeKind.SlotTarget;
            }
            if (name.Length > 2 &&
                name[0] == 'o' && name[1] == 'n' &&
                name[2] >= 'A' && name[2] <= 'Z')
            {
                return WowAttributeKind.Event;
            }

            return isExpression ? WowAttributeKind.Expression : WowAttributeKind.Static;
        }

        private static void PopulateElementChildren(WowTemplateElement elem, List<WowTemplateNode> children)
        {
            var sbText = new StringBuilder();
            var interpCount = 0;
            var textCount = 0;
            WowTemplateInterpolationNode? onlyInterp = null;

            for (var i = 0; i < children.Count; i++)
            {
                var child = children[i];
                elem.ChildNodes.Add(child);

                if (child is WowTemplateElement childElem)
                {
                    elem.Children.Add(childElem);
                }
                else if (child is WowTemplateTextNode textNode)
                {
                    textCount++;
                    sbText.Append(textNode.Text);
                }
                else if (child is WowTemplateInterpolationNode interpNode)
                {
                    interpCount++;
                    onlyInterp = interpNode;
                    sbText.Append('{').Append(interpNode.Expression).Append('}');
                }
            }

            if (sbText.Length > 0)
            {
                var combined = sbText.ToString().Trim();
                if (combined.Length > 0)
                {
                    elem.TextContent = combined;
                    if (interpCount == 1 && textCount == 0 && onlyInterp != null)
                    {
                        elem.TextExpressionSpan = onlyInterp.ExpressionSpan;
                    }
                }
            }
        }

        // =====================================================================
        // Control Flow Parsers (@if / @else if / @else, @for, @switch)
        // =====================================================================

        private WowIfNode ParseIfNode()
        {
            var ifStart = _pos;
            var ifKwEnd = _pos + 3; // "@if"
            var ifKwSpan = _lineMap.GetSpan(ifStart, 3);
            _pos = ifKwEnd;

            var node = new WowIfNode(ifKwSpan);
            var lastEndSpan = ifKwSpan;

            var firstBranch = ParseConditionalBranch("@if", ifKwSpan, requireCondition: true, ref lastEndSpan);
            node.Branches.Add(firstBranch);

            while (true)
            {
                var saved = _pos;
                SkipWhitespaceAndHtmlComments();
                if (_pos >= _end)
                {
                    _pos = saved;
                    break;
                }

                // Match '@else' OR bare 'else' right after '}'
                var elseStart = _pos;
                var matchedElse = false;
                if (_source[_pos] == '@' && WowUiLexer.TryPeekControlKeyword(_source, _pos, _end, out var kw, out var kwEnd) && kw == "@else")
                {
                    _pos = kwEnd;
                    matchedElse = true;
                }
                else if (MatchWord("else", out var wordEnd))
                {
                    _pos = wordEnd;
                    matchedElse = true;
                }

                if (!matchedElse)
                {
                    _pos = saved;
                    break;
                }

                var afterElse = _pos;
                SkipWhitespaceAndHtmlComments();

                // Check for 'else if'
                if (MatchWord("if", out var ifWordEnd))
                {
                    var elseIfSpan = _lineMap.GetSpan(elseStart, ifWordEnd - elseStart);
                    _pos = ifWordEnd;
                    var elseIfBranch = ParseConditionalBranch("@else if", elseIfSpan, requireCondition: true, ref lastEndSpan);
                    node.Branches.Add(elseIfBranch);
                }
                else
                {
                    var elseSpan = _lineMap.GetSpan(elseStart, afterElse - elseStart);
                    var elseBranch = ParseConditionalBranch("@else", elseSpan, requireCondition: false, ref lastEndSpan);
                    node.Branches.Add(elseBranch);
                    break;
                }
            }

            node.SetSpan(CombineSpans(ifKwSpan, lastEndSpan));
            return node;
        }

        private WowIfBranch ParseConditionalBranch(string label, WowSourceSpan kwSpan, bool requireCondition, ref WowSourceSpan lastEndSpan)
        {
            string? condition = null;
            var conditionSpan = WowSourceSpan.Empty;

            if (requireCondition)
            {
                SkipWhitespaceAndHtmlComments();
                if (!TryReadParenExpression(out condition, out conditionSpan, out var parenSpan))
                {
                    _diagnostics.Add(new WowDiagnostic(
                        "WOW016",
                        $"Expected '(condition)' after '{label}'.",
                        WowDiagnosticSeverity.Error,
                        kwSpan));
                    condition = string.Empty;
                }
                else
                {
                    lastEndSpan = parenSpan;
                    if (string.IsNullOrWhiteSpace(condition))
                    {
                        _diagnostics.Add(new WowDiagnostic(
                            "WOW016",
                            $"Empty condition expression in '{label} (...)'.",
                            WowDiagnosticSeverity.Error,
                            parenSpan));
                    }
                }
            }

            var branch = new WowIfBranch(condition, conditionSpan, kwSpan);
            var body = ParseBracedControlFlowBody(label, kwSpan, ref lastEndSpan);
            for (var i = 0; i < body.Count; i++) branch.Body.Add(body[i]);
            return branch;
        }

        private WowForNode ParseForNode()
        {
            var start = _pos;
            var kwSpan = _lineMap.GetSpan(start, 4); // "@for"
            _pos += 4;
            var lastEndSpan = kwSpan;

            SkipWhitespaceAndHtmlComments();
            if (!TryReadParenExpression(out var headerRaw, out var headerInnerSpan, out var parenSpan))
            {
                _diagnostics.Add(new WowDiagnostic(
                    "WOW016",
                    "Expected '(var item in source; key: expr)' after '@for'.",
                    WowDiagnosticSeverity.Error,
                    kwSpan));
                var fallbackBody = ParseBracedControlFlowBody("@for", kwSpan, ref lastEndSpan);
                var broken = new WowForNode(null, "item", kwSpan, string.Empty, kwSpan, null, WowSourceSpan.Empty, null, WowSourceSpan.Empty, CombineSpans(kwSpan, lastEndSpan));
                for (var i = 0; i < fallbackBody.Count; i++) broken.Body.Add(fallbackBody[i]);
                return broken;
            }

            lastEndSpan = parenSpan;

            // Split header clauses by top-level ';' (e.g. "var item in Items; key: item.Id; index: i")
            ParseForHeader(
                headerRaw,
                headerInnerSpan,
                out var itemType,
                out var itemVar,
                out var itemVarSpan,
                out var sourceExpr,
                out var sourceSpan,
                out var keyExpr,
                out var keySpan,
                out var indexVar,
                out var indexVarSpan);

            var body = ParseBracedControlFlowBody("@for", kwSpan, ref lastEndSpan);
            var forNode = new WowForNode(
                itemType,
                itemVar,
                itemVarSpan,
                sourceExpr,
                sourceSpan,
                keyExpr,
                keySpan,
                indexVar,
                indexVarSpan,
                CombineSpans(kwSpan, lastEndSpan));

            for (var i = 0; i < body.Count; i++) forNode.Body.Add(body[i]);
            return forNode;
        }

        private void ParseForHeader(
            string headerRaw,
            WowSourceSpan headerInnerSpan,
            out string? itemType,
            out string itemVar,
            out WowSourceSpan itemVarSpan,
            out string sourceExpr,
            out WowSourceSpan sourceSpan,
            out string? keyExpr,
            out WowSourceSpan keySpan,
            out string? indexVar,
            out WowSourceSpan indexVarSpan)
        {
            itemType = null;
            itemVar = "item";
            itemVarSpan = headerInnerSpan;
            sourceExpr = string.Empty;
            sourceSpan = headerInnerSpan;
            keyExpr = null;
            keySpan = WowSourceSpan.Empty;
            indexVar = null;
            indexVarSpan = WowSourceSpan.Empty;

            var clauseRanges = SplitTopLevelRanges(headerRaw, ';');
            if (clauseRanges.Count == 0)
            {
                _diagnostics.Add(new WowDiagnostic(
                    "WOW016",
                    "Empty '@for (...)' header. Expected '@for (var item in source; key: expr)'.",
                    WowDiagnosticSeverity.Error,
                    headerInnerSpan));
                return;
            }

            // Clause 0: "[var|Type] item in sourceExpr"
            var firstClause = headerRaw.Substring(clauseRanges[0].Start, clauseRanges[0].Length);
            var firstAbsStart = headerInnerSpan.StartOffset + clauseRanges[0].Start;
            var inIdx = FindInKeyword(firstClause);
            if (inIdx < 0)
            {
                _diagnostics.Add(new WowDiagnostic(
                    "WOW016",
                    $"Invalid '@for' header '{firstClause.Trim()}'. Expected 'var item in source'.",
                    WowDiagnosticSeverity.Error,
                    _lineMap.GetTrimmedSpan(_source, firstAbsStart, clauseRanges[0].Length)));
            }
            else
            {
                var lhs = firstClause.Substring(0, inIdx).Trim();
                var rhsRawStart = inIdx + 2;
                sourceSpan = _lineMap.GetTrimmedSpan(_source, firstAbsStart + rhsRawStart, firstClause.Length - rhsRawStart);
                sourceExpr = _source.Substring(sourceSpan.StartOffset, sourceSpan.Length);

                if (TrySplitTypeAndName(lhs, out var parsedType, out var parsedName))
                {
                    itemType = string.Equals(parsedType, "var", StringComparison.Ordinal) ? null : parsedType;
                    itemVar = parsedName;
                    var nameIdx = firstClause.LastIndexOf(parsedName, inIdx, StringComparison.Ordinal);
                    itemVarSpan = nameIdx >= 0
                        ? _lineMap.GetSpan(firstAbsStart + nameIdx, parsedName.Length)
                        : headerInnerSpan;
                }
                else if (IsValidSimpleIdentifier(lhs))
                {
                    itemType = null;
                    itemVar = lhs;
                    itemVarSpan = _lineMap.GetTrimmedSpan(_source, firstAbsStart, inIdx);
                }
                else
                {
                    _diagnostics.Add(new WowDiagnostic(
                        "WOW016",
                        $"Invalid loop variable '{lhs}' in '@for' header.",
                        WowDiagnosticSeverity.Error,
                        _lineMap.GetTrimmedSpan(_source, firstAbsStart, inIdx)));
                }

                if (sourceExpr.Length == 0)
                {
                    _diagnostics.Add(new WowDiagnostic(
                        "WOW016",
                        "Missing collection source expression after 'in' in '@for' header.",
                        WowDiagnosticSeverity.Error,
                        headerInnerSpan));
                }
            }

            // Subsequent clauses: "key: expr" or "index: i"
            for (var c = 1; c < clauseRanges.Count; c++)
            {
                var cStart = clauseRanges[c].Start;
                var cLen = clauseRanges[c].Length;
                var clauseText = headerRaw.Substring(cStart, cLen);
                var trimmedClause = clauseText.Trim();
                if (trimmedClause.Length == 0) continue;

                var colon = clauseText.IndexOf(':');
                if (colon <= 0)
                {
                    _diagnostics.Add(new WowDiagnostic(
                        "WOW016",
                        $"Invalid '@for' clause '{trimmedClause}'. Expected 'key: expr' or 'index: name'.",
                        WowDiagnosticSeverity.Error,
                        _lineMap.GetTrimmedSpan(_source, headerInnerSpan.StartOffset + cStart, cLen)));
                    continue;
                }

                var label = clauseText.Substring(0, colon).Trim();
                var valSpan = _lineMap.GetTrimmedSpan(_source, headerInnerSpan.StartOffset + cStart + colon + 1, cLen - colon - 1);
                var valText = _source.Substring(valSpan.StartOffset, valSpan.Length);

                if (string.Equals(label, "key", StringComparison.Ordinal))
                {
                    keyExpr = valText;
                    keySpan = valSpan;
                    if (valText.Length == 0)
                    {
                        _diagnostics.Add(new WowDiagnostic(
                            "WOW016",
                            "Missing key expression after 'key:' in '@for' header.",
                            WowDiagnosticSeverity.Error,
                            _lineMap.GetTrimmedSpan(_source, headerInnerSpan.StartOffset + cStart, cLen)));
                    }
                }
                else if (string.Equals(label, "index", StringComparison.Ordinal))
                {
                    if (!IsValidSimpleIdentifier(valText))
                    {
                        _diagnostics.Add(new WowDiagnostic(
                            "WOW016",
                            $"Invalid index variable name '{valText}' in '@for' header.",
                            WowDiagnosticSeverity.Error,
                            valSpan));
                    }
                    else
                    {
                        indexVar = valText;
                        indexVarSpan = valSpan;
                    }
                }
                else
                {
                    _diagnostics.Add(new WowDiagnostic(
                        "WOW016",
                        $"Unknown '@for' clause '{label}:'. Expected 'key:' or 'index:'.",
                        WowDiagnosticSeverity.Error,
                        _lineMap.GetTrimmedSpan(_source, headerInnerSpan.StartOffset + cStart, cLen)));
                }
            }
        }

        private WowSwitchNode ParseSwitchNode()
        {
            var start = _pos;
            var kwSpan = _lineMap.GetSpan(start, 7); // "@switch"
            _pos += 7;
            var lastEndSpan = kwSpan;

            SkipWhitespaceAndHtmlComments();
            if (!TryReadParenExpression(out var switchExpr, out var exprSpan, out var parenSpan))
            {
                _diagnostics.Add(new WowDiagnostic(
                    "WOW016",
                    "Expected '(expression)' after '@switch'.",
                    WowDiagnosticSeverity.Error,
                    kwSpan));
                switchExpr = string.Empty;
                exprSpan = kwSpan;
            }
            else
            {
                lastEndSpan = parenSpan;
            }

            var switchNode = new WowSwitchNode(switchExpr, exprSpan, kwSpan);

            SkipWhitespaceAndHtmlComments();
            if (_pos >= _end || _source[_pos] != '{')
            {
                _diagnostics.Add(new WowDiagnostic(
                    "WOW016",
                    "Expected '{' to open '@switch' body.",
                    WowDiagnosticSeverity.Error,
                    kwSpan));
                switchNode.SetSpan(CombineSpans(kwSpan, lastEndSpan));
                return switchNode;
            }

            _pos++; // consume '{'

            while (_pos < _end)
            {
                SkipWhitespaceAndHtmlComments();
                if (_pos >= _end) break;

                if (_source[_pos] == '}')
                {
                    lastEndSpan = _lineMap.GetSpan(_pos, 1);
                    _pos++;
                    switchNode.SetSpan(CombineSpans(kwSpan, lastEndSpan));
                    return switchNode;
                }

                if (_source[_pos] == '@' && WowUiLexer.TryPeekControlKeyword(_source, _pos, _end, out var armKw, out var armKwEnd))
                {
                    if (armKw == "@case")
                    {
                        var armSpan = _lineMap.GetSpan(_pos, armKwEnd - _pos);
                        _pos = armKwEnd;
                        if (!TryReadCaseExpression(out var caseExpr, out var caseExprSpan))
                        {
                            _diagnostics.Add(new WowDiagnostic(
                                "WOW016",
                                "Expected case expression followed by ':' after '@case'.",
                                WowDiagnosticSeverity.Error,
                                armSpan));
                            continue;
                        }

                        var arm = new WowSwitchCase(isDefault: false, caseExpr, caseExprSpan, armSpan);
                        var armBody = ParseNodeList(stopOnCloseBrace: true, stopOnSwitchArm: true, currentElementTag: null, out _);
                        for (var i = 0; i < armBody.Count; i++) arm.Body.Add(armBody[i]);
                        switchNode.Cases.Add(arm);
                        continue;
                    }

                    if (armKw == "@default")
                    {
                        var armSpan = _lineMap.GetSpan(_pos, armKwEnd - _pos);
                        _pos = armKwEnd;
                        SkipWhitespaceAndHtmlComments();
                        if (_pos < _end && _source[_pos] == ':')
                        {
                            _pos++;
                        }
                        else
                        {
                            _diagnostics.Add(new WowDiagnostic(
                                "WOW016",
                                "Expected ':' after '@default'.",
                                WowDiagnosticSeverity.Error,
                                armSpan));
                        }

                        var arm = new WowSwitchCase(isDefault: true, null, WowSourceSpan.Empty, armSpan);
                        var armBody = ParseNodeList(stopOnCloseBrace: true, stopOnSwitchArm: true, currentElementTag: null, out _);
                        for (var i = 0; i < armBody.Count; i++) arm.Body.Add(armBody[i]);
                        switchNode.Cases.Add(arm);
                        continue;
                    }
                }

                // Error recovery inside @switch before any @case/@default: always guarantee forward progress!
                var badStart = _pos;
                if (_source[_pos] == '@')
                {
                    _pos++;
                    while (_pos < _end && WowUiLexer.IsIdentPart(_source[_pos])) _pos++;
                }
                while (_pos < _end && _source[_pos] != '@' && _source[_pos] != '}') _pos++;
                if (_pos == badStart) _pos++;

                _diagnostics.Add(new WowDiagnostic(
                    "WOW016",
                    "Expected '@case <value>:' or '@default:' inside '@switch' block.",
                    WowDiagnosticSeverity.Error,
                    _lineMap.GetTrimmedSpan(_source, badStart, _pos - badStart)));
            }

            _diagnostics.Add(new WowDiagnostic(
                "WOW004",
                "Unclosed '@switch' block; expected '}'.",
                WowDiagnosticSeverity.Error,
                kwSpan));
            switchNode.SetSpan(CombineSpans(kwSpan, _lineMap.GetSpan(_end, 0)));
            return switchNode;
        }

        private List<WowTemplateNode> ParseBracedControlFlowBody(string label, WowSourceSpan kwSpan, ref WowSourceSpan lastEndSpan)
        {
            SkipWhitespaceAndHtmlComments();
            if (_pos >= _end || _source[_pos] != '{')
            {
                _diagnostics.Add(new WowDiagnostic(
                    "WOW016",
                    $"Expected '{{' to open '{label}' body.",
                    WowDiagnosticSeverity.Error,
                    kwSpan));
                return new List<WowTemplateNode>();
            }

            var openBraceSpan = _lineMap.GetSpan(_pos, 1);
            _pos++; // consume '{'

            var body = ParseNodeList(stopOnCloseBrace: true, stopOnSwitchArm: false, currentElementTag: null, out _);

            SkipWhitespaceAndHtmlComments();
            if (_pos < _end && _source[_pos] == '}')
            {
                lastEndSpan = _lineMap.GetSpan(_pos, 1);
                _pos++;
            }
            else
            {
                _diagnostics.Add(new WowDiagnostic(
                    "WOW004",
                    $"Unclosed '{label}' block; expected '}}'.",
                    WowDiagnosticSeverity.Error,
                    openBraceSpan));
                lastEndSpan = _lineMap.GetSpan(_end, 0);
            }

            return body;
        }

        private bool TryReadParenExpression(out string expr, out WowSourceSpan exprSpan, out WowSourceSpan parenSpan)
        {
            expr = string.Empty;
            exprSpan = WowSourceSpan.Empty;
            parenSpan = WowSourceSpan.Empty;

            if (_pos >= _end || _source[_pos] != '(') return false;
            var start = _pos;
            if (!WowUiLexer.TrySkipBalancedParens(_source, ref _pos, _end))
            {
                var eol = Math.Min(_end, WowUiLexer.FindLineEnd(_source, start));
                parenSpan = _lineMap.GetSpan(start, Math.Max(1, eol - start));
                _diagnostics.Add(new WowDiagnostic(
                    "WOW004",
                    "Unclosed '(' in control-flow directive.",
                    WowDiagnosticSeverity.Error,
                    parenSpan));
                _pos = eol;
                return false;
            }

            parenSpan = _lineMap.GetSpan(start, _pos - start);
            exprSpan = _lineMap.GetTrimmedSpan(_source, start + 1, _pos - start - 2);
            expr = _source.Substring(exprSpan.StartOffset, exprSpan.Length);
            return true;
        }

        private bool TryReadCaseExpression(out string expr, out WowSourceSpan exprSpan)
        {
            expr = string.Empty;
            exprSpan = WowSourceSpan.Empty;

            var start = _pos;
            var paren = 0;
            var bracket = 0;
            var brace = 0;
            var ternary = 0;

            while (_pos < _end)
            {
                var c = _source[_pos];
                if (c == '\'')
                {
                    WowUiLexer.SkipCSharpCharLiteral(_source, ref _pos, _end);
                    continue;
                }
                if (WowUiLexer.TrySkipCSharpStringLiteral(_source, ref _pos, _end))
                {
                    continue;
                }
                if (c == '(') paren++;
                else if (c == ')' && paren > 0) paren--;
                else if (c == '[') bracket++;
                else if (c == ']' && bracket > 0) bracket--;
                else if (c == '{') brace++;
                else if (c == '}' && brace > 0) brace--;
                else if (c == '?' && paren == 0 && bracket == 0 && brace == 0)
                {
                    // Skip C# null-coalescing ('??') and null-conditional ('?.' / '?[') operators without treating as ternary
                    if (_pos + 1 < _end && _source[_pos + 1] == '?')
                    {
                        _pos += 2;
                        continue;
                    }
                    if (_pos + 1 < _end && (_source[_pos + 1] == '.' || _source[_pos + 1] == '['))
                    {
                        _pos++;
                        continue;
                    }
                    ternary++;
                }
                else if (c == ':' && paren == 0 && bracket == 0 && brace == 0)
                {
                    if (ternary > 0)
                    {
                        ternary--;
                    }
                    else
                    {
                        exprSpan = _lineMap.GetTrimmedSpan(_source, start, _pos - start);
                        expr = _source.Substring(exprSpan.StartOffset, exprSpan.Length);
                        _pos++; // consume ':'
                        return expr.Length > 0;
                    }
                }
                else if (c == '}' && brace == 0)
                {
                    break;
                }

                _pos++;
            }

            return false;
        }

        private WowTemplateInterpolationNode? ParseInterpolationNode()
        {
            var start = _pos;
            if (!WowUiLexer.TrySkipBalancedBraces(_source, ref _pos, _end))
            {
                var eol = Math.Min(_end, WowUiLexer.FindLineEnd(_source, start));
                _diagnostics.Add(new WowDiagnostic(
                    "WOW004",
                    "Unclosed '{' interpolation expression in template.",
                    WowDiagnosticSeverity.Error,
                    _lineMap.GetSpan(start, Math.Max(1, eol - start))));
                _pos = eol;
                return null;
            }

            var fullLen = _pos - start;
            var fullSpan = _lineMap.GetSpan(start, fullLen);
            var exprSpan = _lineMap.GetUnwrappedBraceExpressionSpan(_source, start, fullLen);
            var expr = _source.Substring(exprSpan.StartOffset, exprSpan.Length);
            return new WowTemplateInterpolationNode(expr, exprSpan, fullSpan);
        }

        private WowTemplateTextNode? ParseTextNode(int textStart, bool stopOnCloseBrace)
        {
            while (_pos < _end)
            {
                var c = _source[_pos];
                if (c == '<' || c == '{') break;
                if (stopOnCloseBrace && c == '}') break;
                if (c == '@' && _pos + 1 < _end && _source[_pos + 1] == '@')
                {
                    _pos += 2;
                    continue;
                }
                if (c == '@' && WowUiLexer.TryPeekControlKeyword(_source, _pos, _end, out _, out _))
                {
                    break;
                }
                _pos++;
            }

            var rawLen = _pos - textStart;
            if (rawLen <= 0) return null;

            var raw = _source.Substring(textStart, rawLen);
            if (string.IsNullOrWhiteSpace(raw)) return null;

            var decoded = DecodeEntities(raw).Replace("@@", "@");
            var span = _lineMap.GetTrimmedSpan(_source, textStart, rawLen);
            return new WowTemplateTextNode(decoded, raw, span);
        }

        private void SkipWhitespaceAndHtmlComments()
        {
            while (_pos < _end)
            {
                if (char.IsWhiteSpace(_source[_pos]))
                {
                    _pos++;
                    continue;
                }

                if (_pos + 3 < _end &&
                    _source[_pos] == '<' && _source[_pos + 1] == '!' &&
                    _source[_pos + 2] == '-' && _source[_pos + 3] == '-')
                {
                    var commentStart = _pos;
                    var close = _source.IndexOf("-->", _pos + 4, StringComparison.Ordinal);
                    if (close < 0 || close + 3 > _end)
                    {
                        _diagnostics.Add(new WowDiagnostic(
                            "WOW004",
                            "Unterminated HTML comment '<!--' in <template>.",
                            WowDiagnosticSeverity.Error,
                            _lineMap.GetSpan(commentStart, 4)));
                        _pos = _end;
                        return;
                    }
                    _pos = close + 3;
                    continue;
                }

                break;
            }
        }

        private bool IsOpenAncestor(string closingTag)
        {
            for (var i = _openElementStack.Count - 2; i >= 0; i--)
            {
                if (string.Equals(_openElementStack[i], closingTag, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private int FindTagClose(int start)
        {
            var inQuote = '\0';
            var braceDepth = 0;
            for (var i = start; i < _end; i++)
            {
                var c = _source[i];
                if (inQuote != '\0')
                {
                    if (c == inQuote) inQuote = '\0';
                    continue;
                }
                if (c == '"' || c == '\'') inQuote = c;
                else if (c == '{') braceDepth++;
                else if (c == '}' && braceDepth > 0) braceDepth--;
                else if (c == '>' && braceDepth == 0) return i;
            }
            return -1;
        }

        private bool MatchWord(string word, out int endPos)
        {
            endPos = _pos;
            if (_pos + word.Length > _end) return false;
            if (string.Compare(_source, _pos, word, 0, word.Length, StringComparison.Ordinal) != 0) return false;
            var after = _pos + word.Length;
            if (after < _end && WowUiLexer.IsIdentPart(_source[after])) return false;
            endPos = after;
            return true;
        }

        private static int FindInKeyword(string clause)
        {
            var angle = 0;
            var paren = 0;
            var bracket = 0;
            for (var i = 0; i + 2 <= clause.Length; i++)
            {
                var c = clause[i];
                if (c == '<') angle++;
                else if (c == '>' && angle > 0) angle--;
                else if (c == '(') paren++;
                else if (c == ')' && paren > 0) paren--;
                else if (c == '[') bracket++;
                else if (c == ']' && bracket > 0) bracket--;
                else if (angle == 0 && paren == 0 && bracket == 0 &&
                         c == 'i' && clause[i + 1] == 'n' &&
                         (i > 0 && char.IsWhiteSpace(clause[i - 1])) &&
                         (i + 2 < clause.Length && char.IsWhiteSpace(clause[i + 2])))
                {
                    return i;
                }
            }
            return -1;
        }

        private static List<(int Start, int Length)> SplitTopLevelRanges(string text, char sep)
        {
            var ranges = new List<(int Start, int Length)>();
            var paren = 0;
            var brace = 0;
            var bracket = 0;
            var quote = '\0';
            var start = 0;
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (quote != '\0')
                {
                    if (c == '\\' && i + 1 < text.Length) { i++; continue; }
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
                    ranges.Add((start, i - start));
                    start = i + 1;
                }
            }
            ranges.Add((start, text.Length - start));
            return ranges;
        }

        private static WowSourceSpan CombineSpans(WowSourceSpan start, WowSourceSpan end)
        {
            if (start.IsEmpty) return end;
            if (end.IsEmpty || end.EndOffset < start.StartOffset) return start;
            return new WowSourceSpan(
                start.StartOffset,
                end.EndOffset - start.StartOffset,
                start.StartLine,
                start.StartColumn,
                end.EndLine,
                end.EndColumn);
        }

        private static bool IsTagNameChar(char c)
            => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
               (c >= '0' && c <= '9') || c == '-' || c == '_' || c == '.';

        private static bool IsAttributeNameChar(char c)
            => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
               (c >= '0' && c <= '9') || c == '-' || c == '_' || c == ':' || c == '@';
    }

    // =========================================================================
    // 4. Shared Helpers
    // =========================================================================

    private static bool IsValidSimpleIdentifier(string ident)
    {
        if (string.IsNullOrEmpty(ident)) return false;
        if (!(char.IsLetter(ident[0]) || ident[0] == '_')) return false;
        for (var i = 1; i < ident.Length; i++)
        {
            var c = ident[i];
            if (!(char.IsLetterOrDigit(c) || c == '_')) return false;
        }
        return true;
    }

    private static bool IsValidQualifiedIdentifier(string typeName)
    {
        if (string.IsNullOrWhiteSpace(typeName)) return false;

        var expectStart = true;
        for (var i = 0; i < typeName.Length; i++)
        {
            var c = typeName[i];
            if (expectStart)
            {
                if (!(char.IsLetter(c) || c == '_')) return false;
                expectStart = false;
            }
            else if (c == '.')
            {
                expectStart = true;
            }
            else if (!(char.IsLetterOrDigit(c) || c == '_'))
            {
                return false;
            }
        }

        return !expectStart;
    }

    private static bool IsValidTypeExpression(string typeExpr)
    {
        if (string.IsNullOrWhiteSpace(typeExpr)) return false;

        var angle = 0;
        var hasIdent = false;
        for (var i = 0; i < typeExpr.Length; i++)
        {
            var c = typeExpr[i];
            if (char.IsLetter(c) || c == '_')
            {
                hasIdent = true;
            }
            else if (char.IsDigit(c) || c == '.' || c == '?' || c == '[' || c == ']')
            {
                continue;
            }
            else if (c == '<')
            {
                angle++;
            }
            else if (c == '>')
            {
                if (angle == 0) return false;
                angle--;
            }
            else if (c == ',' || c == ' ' || c == '\t')
            {
                if (c == ',' && angle == 0) return false;
            }
            else if (c == ':' && i + 1 < typeExpr.Length && typeExpr[i + 1] == ':')
            {
                i++;
            }
            else
            {
                return false;
            }
        }

        return hasIdent && angle == 0;
    }

    private static string DecodeEntities(string text)
        => text
            .Replace("&amp;", "&")
            .Replace("&lt;", "<")
            .Replace("&gt;", ">")
            .Replace("&quot;", "\"")
            .Replace("&#39;", "'")
            .Replace("&apos;", "'");
}
