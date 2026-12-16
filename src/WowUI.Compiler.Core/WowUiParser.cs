using System;
using System.Collections.Generic;
using System.Text;

namespace WowUI.Compiler.Core;

public enum WowDiagnosticSeverity
{
    Info = 1,
    Warning = 2,
    Error = 3
}

public sealed class WowDiagnostic
{
    public string Code { get; }
    public string Message { get; }
    public WowDiagnosticSeverity Severity { get; }
    public int Line { get; }          // 1-based start line
    public int Column { get; }        // 1-based start column
    public int Length { get; }        // UTF-16 character length
    public int StartOffset { get; }   // 0-based UTF-16 offset in original source
    public int EndLine { get; }       // 1-based end line
    public int EndColumn { get; }     // 1-based end column (exclusive)
    public WowSourceSpan Span { get; }

    public WowDiagnostic(string code, string message, WowDiagnosticSeverity severity, WowSourceSpan span)
    {
        Code = code;
        Message = message;
        Severity = severity;
        Span = span;
        StartOffset = span.StartOffset;
        Length = span.Length;
        Line = span.StartLine;
        Column = span.StartColumn;
        EndLine = span.EndLine;
        EndColumn = span.EndColumn;
    }

    public WowDiagnostic(string code, string message, WowDiagnosticSeverity severity, int line, int column, int length = 1)
        : this(
            code,
            message,
            severity,
            new WowSourceSpan(
                startOffset: 0,
                length: Math.Max(0, length),
                startLine: Math.Max(1, line),
                startColumn: Math.Max(1, column),
                endLine: Math.Max(1, line),
                endColumn: Math.Max(1, column) + Math.Max(0, length)))
    {
    }
}

public sealed class WowParamDirective
{
    public string TypeName { get; }
    public string PropertyName { get; }
    public string? DefaultExpression { get; }
    public int Line { get; }
    public WowSourceSpan DefaultExpressionSpan { get; }

    public WowParamDirective(
        string typeName,
        string propertyName,
        string? defaultExpression,
        int line,
        WowSourceSpan defaultExpressionSpan = default)
    {
        TypeName = typeName;
        PropertyName = propertyName;
        DefaultExpression = defaultExpression;
        Line = line;
        DefaultExpressionSpan = defaultExpressionSpan;
    }
}

public sealed class WowTemplateElement
{
    public string Tag { get; }
    public Dictionary<string, string> Attributes { get; } = new Dictionary<string, string>(StringComparer.Ordinal);
    public Dictionary<string, WowSourceSpan> AttributeValueSpans { get; } = new Dictionary<string, WowSourceSpan>(StringComparer.Ordinal);
    public List<WowTemplateElement> Children { get; } = new List<WowTemplateElement>();
    public string? TextContent { get; set; }
    public WowSourceSpan TextExpressionSpan { get; set; }
    public WowSourceSpan TagSpan { get; }
    public int Line { get; }

    public WowTemplateElement(string tag, int line, WowSourceSpan tagSpan = default)
    {
        Tag = tag;
        Line = line;
        TagSpan = tagSpan;
    }
}

public sealed class WowCssDeclaration
{
    public string Property { get; }
    public string RawValue { get; }
    public int Line { get; }
    public WowSourceSpan ValueSpan { get; }

    public WowCssDeclaration(string property, string rawValue, int line, WowSourceSpan valueSpan = default)
    {
        Property = property;
        RawValue = rawValue;
        Line = line;
        ValueSpan = valueSpan;
    }
}

public sealed class WowCssRule
{
    public string Selector { get; }
    public List<WowCssDeclaration> Declarations { get; } = new List<WowCssDeclaration>();
    public int Line { get; }
    public WowSourceSpan SelectorSpan { get; }

    public WowCssRule(string selector, int line, WowSourceSpan selectorSpan = default)
    {
        Selector = selector;
        Line = line;
        SelectorSpan = selectorSpan;
    }
}

public sealed class WowUiDocument
{
    public string FilePath { get; }
    public string ComponentName { get; }
    public int SourceLength { get; set; }
    public string Namespace { get; set; } = "WowUI.Generated";
    public List<string> Usings { get; } = new List<string>();
    public List<WowParamDirective> Params { get; } = new List<WowParamDirective>();
    public string ScriptCode { get; set; } = string.Empty;
    public int ScriptStartLine { get; set; } = 1;
    public string TemplateRaw { get; set; } = string.Empty;
    public int TemplateStartLine { get; set; } = 1;
    public WowTemplateElement? TemplateRoot { get; set; }
    public string StyleRaw { get; set; } = string.Empty;
    public int StyleStartLine { get; set; } = 1;
    public string? StyleTokenType { get; set; }
    public bool StyleScoped { get; set; } = true;
    public List<WowCssRule> CssRules { get; } = new List<WowCssRule>();
    public List<WowDiagnostic> Diagnostics { get; } = new List<WowDiagnostic>();

    public WowUiDocument(string filePath, string componentName)
    {
        FilePath = filePath;
        ComponentName = componentName;
    }
}

/// <summary>
/// Shared zero-dependency .wowui parser powering BOTH Roslyn Source Generator and VS/VSCode LSP server.
/// Records exact UTF-16 <see cref="WowSourceSpan"/> ranges for diagnostics and embedded C# expressions.
/// </summary>
public static class WowUiParser
{
    private static readonly char[] DirectiveSeparators = { ' ', '\t' };

    public static WowUiDocument Parse(string filePath, string source)
    {
        source ??= string.Empty;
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

        ParseDirectives(source, lineMap, doc);

        if (ExtractSection(source, "script", lineMap, out var scriptCode, out _, out _, out var scriptStartLine, out _))
        {
            doc.ScriptCode = scriptCode;
            doc.ScriptStartLine = scriptStartLine;
        }

        var hasTemplate = ExtractSection(
            source, "template", lineMap,
            out var templateRaw, out var templateContentOffset, out _, out var templateStartLine, out _);
        doc.TemplateRaw = templateRaw;
        doc.TemplateStartLine = templateStartLine;

        if (!hasTemplate)
        {
            var firstLineEnd = 0;
            while (firstLineEnd < source.Length && source[firstLineEnd] != '\r' && source[firstLineEnd] != '\n')
            {
                firstLineEnd++;
            }
            doc.Diagnostics.Add(new WowDiagnostic(
                "WOW002",
                "Missing <template> section in .wowui file.",
                WowDiagnosticSeverity.Error,
                lineMap.GetSpan(0, firstLineEnd)));
        }
        else
        {
            doc.TemplateRoot = ParseTemplate(source, templateRaw, templateContentOffset, lineMap, doc.Diagnostics);
        }

        if (ExtractSection(
                source, "style", lineMap,
                out var styleRaw, out var styleContentOffset, out var styleHeaderOffset, out var styleStartLine, out var styleHeader))
        {
            doc.StyleRaw = styleRaw;
            doc.StyleStartLine = styleStartLine;
            doc.StyleScoped = HasTagAttribute(styleHeader, "scoped");

            if (TryExtractAttributeValue(styleHeader, "token", out var rawToken, out var attrRelStart, out var attrRelLen))
            {
                var trimmedToken = rawToken.Trim();
                if (trimmedToken.Length == 0 || !IsValidTokenTypeName(trimmedToken))
                {
                    var attrSpan = lineMap.GetSpan(styleHeaderOffset + attrRelStart, attrRelLen);
                    doc.Diagnostics.Add(new WowDiagnostic(
                        "WOW010",
                        $"Invalid <style token=\"{rawToken}\"> type name. Expected a valid C# type identifier (e.g. AliasToken or ButtonToken).",
                        WowDiagnosticSeverity.Error,
                        attrSpan));
                    doc.StyleTokenType = "AliasToken";
                }
                else
                {
                    doc.StyleTokenType = trimmedToken;
                }
            }
            else
            {
                doc.StyleTokenType = "AliasToken";
            }

            ParseCssRules(source, styleRaw, styleContentOffset, lineMap, doc.CssRules, doc.Diagnostics);
            ValidateCssSelectors(doc.CssRules, doc.Diagnostics);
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

    private static void ParseDirectives(string source, SourceLineMap lineMap, WowUiDocument doc)
    {
        var pos = 0;
        var len = source.Length;

        while (pos < len)
        {
            var lineStart = pos;
            var lineEnd = pos;
            while (lineEnd < len && source[lineEnd] != '\r' && source[lineEnd] != '\n')
            {
                lineEnd++;
            }

            var nextLine = lineEnd;
            if (nextLine < len && source[nextLine] == '\r') nextLine++;
            if (nextLine < len && source[nextLine] == '\n') nextLine++;

            var trimmedStart = lineStart;
            while (trimmedStart < lineEnd && char.IsWhiteSpace(source[trimmedStart])) trimmedStart++;
            var trimmedEnd = lineEnd;
            while (trimmedEnd > trimmedStart && char.IsWhiteSpace(source[trimmedEnd - 1])) trimmedEnd--;

            var trimmed = source.Substring(trimmedStart, trimmedEnd - trimmedStart);
            pos = nextLine;

            if (trimmed.StartsWith("<script", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("<template", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("<style", StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            if (trimmed.StartsWith("@namespace ", StringComparison.Ordinal))
            {
                doc.Namespace = trimmed.Substring("@namespace ".Length).Trim().TrimEnd(';');
            }
            else if (trimmed.StartsWith("@using ", StringComparison.Ordinal))
            {
                var u = trimmed.Substring("@using ".Length).Trim().TrimEnd(';');
                if (u.Length > 0) doc.Usings.Add(u);
            }
            else if (trimmed.StartsWith("@param ", StringComparison.Ordinal))
            {
                lineMap.GetLineAndColumn(trimmedStart, out var lineNum, out _);
                var bodyOffset = trimmedStart + "@param ".Length;
                var bodyEnd = trimmedEnd;
                while (bodyEnd > bodyOffset && source[bodyEnd - 1] == ';') bodyEnd--;
                var bodyRaw = source.Substring(bodyOffset, bodyEnd - bodyOffset);

                string? defaultExpr = null;
                var defaultSpan = WowSourceSpan.Empty;
                var eq = bodyRaw.IndexOf('=');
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

                var parts = declPart.Split(DirectiveSeparators, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2)
                {
                    doc.Params.Add(new WowParamDirective(parts[0], parts[1], defaultExpr, lineNum, defaultSpan));
                }
                else
                {
                    doc.Diagnostics.Add(new WowDiagnostic(
                        "WOW003",
                        $"Invalid @param directive syntax: '{trimmed}'. Expected '@param Type Name [= default]'.",
                        WowDiagnosticSeverity.Error,
                        lineMap.GetSpan(trimmedStart, trimmedEnd - trimmedStart)));
                }
            }
        }
    }

    private static bool ExtractSection(
        string source,
        string tagName,
        SourceLineMap lineMap,
        out string content,
        out int contentStartOffset,
        out int openTagStartOffset,
        out int startLine,
        out string openTagHeader)
    {
        content = string.Empty;
        contentStartOffset = 0;
        openTagStartOffset = 0;
        startLine = 1;
        openTagHeader = string.Empty;

        var openToken = "<" + tagName;
        var openIdx = source.IndexOf(openToken, StringComparison.OrdinalIgnoreCase);
        if (openIdx < 0) return false;

        var openEnd = source.IndexOf('>', openIdx);
        if (openEnd < 0) return false;

        openTagStartOffset = openIdx;
        openTagHeader = source.Substring(openIdx, openEnd - openIdx + 1);
        var closeToken = "</" + tagName + ">";
        var closeIdx = source.IndexOf(closeToken, openEnd + 1, StringComparison.OrdinalIgnoreCase);
        if (closeIdx < 0) return false;

        contentStartOffset = openEnd + 1;
        lineMap.GetLineAndColumn(contentStartOffset, out startLine, out _);
        content = source.Substring(contentStartOffset, closeIdx - contentStartOffset);
        return true;
    }

    private static bool HasTagAttribute(string tagHeader, string attrName)
    {
        var i = 0;
        var len = tagHeader.Length;
        while (i < len && tagHeader[i] != '<') i++;
        if (i < len) i++;
        while (i < len && !char.IsWhiteSpace(tagHeader[i]) && tagHeader[i] != '>' && tagHeader[i] != '/') i++;

        while (i < len)
        {
            while (i < len && char.IsWhiteSpace(tagHeader[i])) i++;
            if (i >= len || tagHeader[i] == '>' || tagHeader[i] == '/') break;

            var nameStart = i;
            while (i < len && !char.IsWhiteSpace(tagHeader[i]) && tagHeader[i] != '=' && tagHeader[i] != '>' && tagHeader[i] != '/') i++;
            var name = tagHeader.Substring(nameStart, i - nameStart);

            while (i < len && char.IsWhiteSpace(tagHeader[i])) i++;
            if (i < len && tagHeader[i] == '=')
            {
                i++;
                while (i < len && char.IsWhiteSpace(tagHeader[i])) i++;
                if (i < len && (tagHeader[i] == '"' || tagHeader[i] == '\''))
                {
                    var q = tagHeader[i++];
                    while (i < len && tagHeader[i] != q) i++;
                    if (i < len) i++;
                }
                else
                {
                    while (i < len && !char.IsWhiteSpace(tagHeader[i]) && tagHeader[i] != '>') i++;
                }
            }

            if (string.Equals(name, attrName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryExtractAttributeValue(
        string tagHeader,
        string attrName,
        out string value,
        out int attrStart,
        out int attrLength)
    {
        value = string.Empty;
        attrStart = 0;
        attrLength = tagHeader.Length;
        var i = 0;
        var len = tagHeader.Length;
        while (i < len && tagHeader[i] != '<') i++;
        if (i < len) i++;
        while (i < len && !char.IsWhiteSpace(tagHeader[i]) && tagHeader[i] != '>' && tagHeader[i] != '/') i++;

        while (i < len)
        {
            while (i < len && char.IsWhiteSpace(tagHeader[i])) i++;
            if (i >= len || tagHeader[i] == '>' || tagHeader[i] == '/') break;

            var nameStart = i;
            while (i < len && !char.IsWhiteSpace(tagHeader[i]) && tagHeader[i] != '=' && tagHeader[i] != '>' && tagHeader[i] != '/') i++;
            var name = tagHeader.Substring(nameStart, i - nameStart);

            while (i < len && char.IsWhiteSpace(tagHeader[i])) i++;
            if (i < len && tagHeader[i] == '=')
            {
                i++;
                while (i < len && char.IsWhiteSpace(tagHeader[i])) i++;
                string attrVal;
                if (i < len && (tagHeader[i] == '"' || tagHeader[i] == '\''))
                {
                    var q = tagHeader[i++];
                    var valStart = i;
                    while (i < len && tagHeader[i] != q) i++;
                    attrVal = tagHeader.Substring(valStart, i - valStart);
                    if (i < len) i++;
                }
                else
                {
                    var valStart = i;
                    while (i < len && !char.IsWhiteSpace(tagHeader[i]) && tagHeader[i] != '>' && tagHeader[i] != '/') i++;
                    attrVal = tagHeader.Substring(valStart, i - valStart);
                }

                if (string.Equals(name, attrName, StringComparison.OrdinalIgnoreCase))
                {
                    value = attrVal;
                    attrStart = nameStart;
                    attrLength = i - nameStart;
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsValidTokenTypeName(string typeName)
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

    private static WowTemplateElement? ParseTemplate(
        string source,
        string raw,
        int templateStartOffset,
        SourceLineMap lineMap,
        List<WowDiagnostic> diagnostics)
    {
        var pos = 0;
        var stack = new Stack<WowTemplateElement>();
        WowTemplateElement? root = null;

        while (pos < raw.Length)
        {
            var lt = raw.IndexOf('<', pos);
            if (lt < 0)
            {
                AppendTemplateText(source, raw, templateStartOffset, pos, raw.Length - pos, stack, lineMap);
                break;
            }

            if (lt > pos && stack.Count > 0)
            {
                AppendTemplateText(source, raw, templateStartOffset, pos, lt - pos, stack, lineMap);
            }

            if (lt + 3 < raw.Length && raw.Substring(lt, 4) == "<!--")
            {
                var commentEnd = raw.IndexOf("-->", lt + 4, StringComparison.Ordinal);
                pos = commentEnd >= 0 ? commentEnd + 3 : raw.Length;
                continue;
            }

            var gt = FindTagClose(raw, lt + 1);
            if (gt < 0)
            {
                var unclosedEnd = lt + 1;
                while (unclosedEnd < raw.Length && raw[unclosedEnd] != '\r' && raw[unclosedEnd] != '\n') unclosedEnd++;
                var span = lineMap.GetSpan(templateStartOffset + lt, Math.Max(1, unclosedEnd - lt));
                diagnostics.Add(new WowDiagnostic("WOW004", "Unclosed template tag.", WowDiagnosticSeverity.Error, span));
                break;
            }

            var tagSpan = lineMap.GetSpan(templateStartOffset + lt, gt - lt + 1);
            var insideStart = lt + 1;
            var insideEnd = gt;
            while (insideStart < insideEnd && char.IsWhiteSpace(raw[insideStart])) insideStart++;
            while (insideEnd > insideStart && char.IsWhiteSpace(raw[insideEnd - 1])) insideEnd--;

            var inside = raw.Substring(insideStart, insideEnd - insideStart);
            pos = gt + 1;

            if (inside.Length == 0) continue;

            if (inside[0] == '/')
            {
                var closingTag = inside.Substring(1).Trim();
                if (stack.Count == 0 || !string.Equals(stack.Peek().Tag, closingTag, StringComparison.OrdinalIgnoreCase))
                {
                    diagnostics.Add(new WowDiagnostic(
                        "WOW005",
                        $"Mismatched closing tag '</{closingTag}>'.",
                        WowDiagnosticSeverity.Error,
                        tagSpan));
                }
                else
                {
                    stack.Pop();
                }
                continue;
            }

            var selfClosing = inside.EndsWith('/');
            if (selfClosing)
            {
                insideEnd--;
                while (insideEnd > insideStart && char.IsWhiteSpace(raw[insideEnd - 1])) insideEnd--;
                inside = raw.Substring(insideStart, insideEnd - insideStart);
            }

            var elem = ParseOpenTag(source, inside, templateStartOffset + insideStart, tagSpan, lineMap);
            if (stack.Count > 0)
            {
                stack.Peek().Children.Add(elem);
            }
            else if (root == null)
            {
                root = elem;
            }
            else
            {
                diagnostics.Add(new WowDiagnostic(
                    "WOW006",
                    "Template must have a single root element.",
                    WowDiagnosticSeverity.Warning,
                    tagSpan));
            }

            if (!selfClosing) stack.Push(elem);
        }

        if (stack.Count > 0)
        {
            var unclosed = stack.Peek();
            diagnostics.Add(new WowDiagnostic(
                "WOW007",
                $"Unclosed element '<{unclosed.Tag}>'.",
                WowDiagnosticSeverity.Error,
                unclosed.TagSpan));
        }

        return root;
    }

    private static void AppendTemplateText(
        string source,
        string raw,
        int templateStartOffset,
        int relStart,
        int relLength,
        Stack<WowTemplateElement> stack,
        SourceLineMap lineMap)
    {
        if (stack.Count == 0 || relLength <= 0) return;

        var rawSlice = raw.Substring(relStart, relLength);
        var trimmed = rawSlice.Trim();
        if (trimmed.Length == 0) return;

        var decoded = DecodeEntities(trimmed);
        var target = stack.Peek();
        var wasEmpty = string.IsNullOrEmpty(target.TextContent);
        target.TextContent = (target.TextContent ?? string.Empty) + decoded;

        if (wasEmpty && trimmed.StartsWith('{') && trimmed.EndsWith('}'))
        {
            target.TextExpressionSpan = lineMap.GetUnwrappedBraceExpressionSpan(
                source,
                templateStartOffset + relStart,
                relLength);
        }
    }

    private static int FindTagClose(string raw, int start)
    {
        var inQuote = '\0';
        var braceDepth = 0;
        for (var i = start; i < raw.Length; i++)
        {
            var c = raw[i];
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

    private static WowTemplateElement ParseOpenTag(
        string source,
        string inside,
        int insideAbsOffset,
        WowSourceSpan tagSpan,
        SourceLineMap lineMap)
    {
        var i = 0;
        while (i < inside.Length && !char.IsWhiteSpace(inside[i])) i++;
        var tag = inside.Substring(0, i);
        var elem = new WowTemplateElement(tag, tagSpan.StartLine, tagSpan);

        while (i < inside.Length)
        {
            while (i < inside.Length && char.IsWhiteSpace(inside[i])) i++;
            if (i >= inside.Length) break;

            var nameStart = i;
            while (i < inside.Length && inside[i] != '=' && !char.IsWhiteSpace(inside[i])) i++;
            var attrName = inside.Substring(nameStart, i - nameStart);
            if (attrName.Length == 0) break;

            while (i < inside.Length && char.IsWhiteSpace(inside[i])) i++;
            if (i < inside.Length && inside[i] == '=')
            {
                i++;
                while (i < inside.Length && char.IsWhiteSpace(inside[i])) i++;
                if (i < inside.Length && (inside[i] == '"' || inside[i] == '\''))
                {
                    var q = inside[i++];
                    var valStart = i;
                    while (i < inside.Length && inside[i] != q) i++;
                    var valLen = i - valStart;
                    elem.Attributes[attrName] = inside.Substring(valStart, valLen);
                    elem.AttributeValueSpans[attrName] = lineMap.GetSpan(insideAbsOffset + valStart, valLen);
                    if (i < inside.Length) i++;
                }
                else if (i < inside.Length && inside[i] == '{')
                {
                    var valStart = i;
                    var depth = 0;
                    var inQuote = '\0';
                    while (i < inside.Length)
                    {
                        var ch = inside[i];
                        if (inQuote != '\0')
                        {
                            if (ch == '\\' && i + 1 < inside.Length) { i += 2; continue; }
                            if (ch == inQuote) inQuote = '\0';
                            i++;
                            continue;
                        }
                        if (ch == '"' || ch == '\'') inQuote = ch;
                        else if (ch == '{') depth++;
                        else if (ch == '}') { depth--; if (depth == 0) { i++; break; } }
                        i++;
                    }
                    var valLen = i - valStart;
                    elem.Attributes[attrName] = inside.Substring(valStart, valLen);
                    elem.AttributeValueSpans[attrName] = lineMap.GetUnwrappedBraceExpressionSpan(
                        source,
                        insideAbsOffset + valStart,
                        valLen);
                }
            }
            else
            {
                elem.Attributes[attrName] = "true";
                elem.AttributeValueSpans[attrName] = lineMap.GetSpan(insideAbsOffset + nameStart, attrName.Length);
            }
        }

        return elem;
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
           pseudo == "checked";

    private static void ParseCssRules(
        string source,
        string css,
        int styleStartOffset,
        SourceLineMap lineMap,
        List<WowCssRule> rules,
        List<WowDiagnostic> diagnostics)
    {
        var pos = 0;
        ParseCssBlock(source, css, styleStartOffset, ref pos, string.Empty, WowSourceSpan.Empty, lineMap, rules, diagnostics);
    }

    private static void ParseCssBlock(
        string source,
        string css,
        int styleStartOffset,
        ref int pos,
        string parentSelector,
        WowSourceSpan parentSelectorSpan,
        SourceLineMap lineMap,
        List<WowCssRule> rules,
        List<WowDiagnostic> diagnostics)
    {
        WowCssRule? currentRule = null;
        if (parentSelector.Length > 0)
        {
            currentRule = new WowCssRule(parentSelector, parentSelectorSpan.StartLine, parentSelectorSpan);
            rules.Add(currentRule);
        }

        while (pos < css.Length)
        {
            SkipCssWhitespaceAndComments(css, ref pos);
            if (pos >= css.Length) break;
            if (css[pos] == '}')
            {
                pos++;
                return;
            }

            var start = pos;
            var braceDepth = 0;
            var quote = '\0';
            while (pos < css.Length)
            {
                var c = css[pos];
                if (quote != '\0')
                {
                    if (c == '\\' && pos + 1 < css.Length) { pos += 2; continue; }
                    if (c == quote) quote = '\0';
                    pos++;
                    continue;
                }

                if (c == '"' || c == '\'')
                {
                    quote = c;
                    pos++;
                    continue;
                }

                if (c == '{' && braceDepth == 0)
                {
                    var prefix = css.Substring(start, pos - start).Trim();
                    if (IsDeclarationTokenInterpolation(prefix, currentRule != null))
                    {
                        braceDepth++;
                        pos++;
                        continue;
                    }

                    var selectorSpan = lineMap.GetTrimmedSpan(source, styleStartOffset + start, pos - start);
                    pos++; // consume '{'
                    var resolvedSelector = ResolveSelector(parentSelector, prefix);
                    ParseCssBlock(source, css, styleStartOffset, ref pos, resolvedSelector, selectorSpan, lineMap, rules, diagnostics);
                    break;
                }

                if (c == '{') braceDepth++;
                else if (c == '}' && braceDepth > 0) braceDepth--;
                else if ((c == ';' || c == '}') && braceDepth == 0)
                {
                    var rawDeclLen = pos - start;
                    var declSpan = lineMap.GetTrimmedSpan(source, styleStartOffset + start, rawDeclLen);
                    var declText = css.Substring(start, rawDeclLen).Trim();
                    if (c == ';') pos++;
                    if (declText.Length > 0)
                    {
                        var colon = declText.IndexOf(':');
                        if (colon > 0 && currentRule != null)
                        {
                            var prop = declText.Substring(0, colon).Trim();
                            var val = declText.Substring(colon + 1).Trim();
                            var valAbsStart = declSpan.StartOffset + colon + 1;
                            var valRawLen = declSpan.Length - colon - 1;
                            var valSpan = lineMap.GetUnwrappedBraceExpressionSpan(source, valAbsStart, valRawLen);
                            currentRule.Declarations.Add(new WowCssDeclaration(prop, val, declSpan.StartLine, valSpan));
                        }
                        else if (currentRule != null)
                        {
                            diagnostics.Add(new WowDiagnostic(
                                "WOW008",
                                $"Invalid CSS declaration '{declText}'.",
                                WowDiagnosticSeverity.Warning,
                                declSpan));
                        }
                    }
                    break;
                }
                pos++;
            }
        }
    }

    private static bool IsDeclarationTokenInterpolation(string prefix, bool insideRule)
    {
        if (!insideRule) return false;
        var colonIdx = prefix.IndexOf(':');
        if (colonIdx <= 0) return false;

        for (var i = 0; i < colonIdx; i++)
        {
            var ch = prefix[i];
            var isIdent = (ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z') ||
                          (ch >= '0' && ch <= '9') || ch == '-' || ch == '_';
            if (!isIdent) return false;
        }

        if (colonIdx == prefix.Length - 1) return true;
        return char.IsWhiteSpace(prefix[colonIdx + 1]);
    }

    private static string ResolveSelector(string parent, string child)
    {
        if (string.IsNullOrEmpty(parent)) return child;

        var parentParts = CssSelectorParser.SplitTopLevelComma(parent);
        var childParts = CssSelectorParser.SplitTopLevelComma(child);
        var combined = new List<string>(parentParts.Count * childParts.Count);

        for (var i = 0; i < parentParts.Count; i++)
        {
            var p = parentParts[i].Trim();
            if (p.Length == 0) continue;

            for (var j = 0; j < childParts.Count; j++)
            {
                var c = childParts[j].Trim();
                if (c.Length == 0) continue;

                if (c.Contains('&'))
                {
                    combined.Add(c.Replace("&", p));
                }
                else
                {
                    combined.Add(p + " " + c);
                }
            }
        }

        return string.Join(", ", combined);
    }

    private static void SkipCssWhitespaceAndComments(string css, ref int pos)
    {
        while (pos < css.Length)
        {
            if (char.IsWhiteSpace(css[pos])) { pos++; continue; }
            if (pos + 1 < css.Length && css[pos] == '/' && css[pos + 1] == '*')
            {
                var end = css.IndexOf("*/", pos + 2, StringComparison.Ordinal);
                pos = end >= 0 ? end + 2 : css.Length;
                continue;
            }
            break;
        }
    }

    private static string DecodeEntities(string text)
        => text.Replace("&amp;", "&").Replace("&lt;", "<").Replace("&gt;", ">").Replace("&quot;", "\"");
}
