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
    public int Line { get; }       // 1-based
    public int Column { get; }     // 1-based
    public int Length { get; }

    public WowDiagnostic(string code, string message, WowDiagnosticSeverity severity, int line, int column, int length = 1)
    {
        Code = code;
        Message = message;
        Severity = severity;
        Line = line;
        Column = column;
        Length = length;
    }
}

public sealed class WowParamDirective
{
    public string TypeName { get; }
    public string PropertyName { get; }
    public string? DefaultExpression { get; }
    public int Line { get; }

    public WowParamDirective(string typeName, string propertyName, string? defaultExpression, int line)
    {
        TypeName = typeName;
        PropertyName = propertyName;
        DefaultExpression = defaultExpression;
        Line = line;
    }
}

public sealed class WowTemplateElement
{
    public string Tag { get; }
    public Dictionary<string, string> Attributes { get; } = new Dictionary<string, string>(StringComparer.Ordinal);
    public List<WowTemplateElement> Children { get; } = new List<WowTemplateElement>();
    public string? TextContent { get; set; }
    public int Line { get; }

    public WowTemplateElement(string tag, int line)
    {
        Tag = tag;
        Line = line;
    }
}

public sealed class WowCssDeclaration
{
    public string Property { get; }
    public string RawValue { get; }
    public int Line { get; }

    public WowCssDeclaration(string property, string rawValue, int line)
    {
        Property = property;
        RawValue = rawValue;
        Line = line;
    }
}

public sealed class WowCssRule
{
    public string Selector { get; }
    public List<WowCssDeclaration> Declarations { get; } = new List<WowCssDeclaration>();
    public int Line { get; }

    public WowCssRule(string selector, int line)
    {
        Selector = selector;
        Line = line;
    }
}

public sealed class WowUiDocument
{
    public string FilePath { get; }
    public string ComponentName { get; }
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
/// </summary>
public static class WowUiParser
{
    private static readonly char[] DirectiveSeparators = { ' ', '\t' };
    public static WowUiDocument Parse(string filePath, string source)
    {
        var componentName = ExtractComponentName(filePath);
        var doc = new WowUiDocument(filePath, componentName);

        if (string.IsNullOrWhiteSpace(source))
        {
            doc.Diagnostics.Add(new WowDiagnostic("WOW001", "Empty .wowui component file.", WowDiagnosticSeverity.Warning, 1, 1));
            return doc;
        }

        ParseDirectives(source, doc);
        ExtractSection(source, "script", out var scriptCode, out var scriptStartLine, out _);
        doc.ScriptCode = scriptCode;
        doc.ScriptStartLine = scriptStartLine;

        var hasTemplate = ExtractSection(source, "template", out var templateRaw, out var templateStartLine, out _);
        doc.TemplateRaw = templateRaw;
        doc.TemplateStartLine = templateStartLine;

        if (!hasTemplate)
        {
            doc.Diagnostics.Add(new WowDiagnostic("WOW002", "Missing <template> section in .wowui file.", WowDiagnosticSeverity.Error, 1, 1));
        }
        else
        {
            doc.TemplateRoot = ParseTemplate(templateRaw, templateStartLine, doc.Diagnostics);
        }

        if (ExtractSection(source, "style", out var styleRaw, out var styleStartLine, out var styleHeader))
        {
            doc.StyleRaw = styleRaw;
            doc.StyleStartLine = styleStartLine;
            doc.StyleScoped = styleHeader.Contains("scoped", StringComparison.OrdinalIgnoreCase);
            doc.StyleTokenType = ExtractAttributeValue(styleHeader, "token") ?? "AliasToken";
            ParseCssRules(styleRaw, styleStartLine, doc.CssRules, doc.Diagnostics);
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

    private static void ParseDirectives(string source, WowUiDocument doc)
    {
        var lines = source.Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var trimmed = lines[i].Trim();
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
                var body = trimmed.Substring("@param ".Length).Trim().TrimEnd(';');
                string? defaultExpr = null;
                var eq = body.IndexOf('=');
                if (eq > 0)
                {
                    defaultExpr = body.Substring(eq + 1).Trim();
                    body = body.Substring(0, eq).Trim();
                }

                var parts = body.Split(DirectiveSeparators, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2)
                {
                    doc.Params.Add(new WowParamDirective(parts[0], parts[1], defaultExpr, i + 1));
                }
                else
                {
                    doc.Diagnostics.Add(new WowDiagnostic(
                        "WOW003",
                        $"Invalid @param directive syntax: '{trimmed}'. Expected '@param Type Name [= default]'.",
                        WowDiagnosticSeverity.Error,
                        i + 1, 1, trimmed.Length));
                }
            }
        }
    }

    private static bool ExtractSection(string source, string tagName, out string content, out int startLine, out string openTagHeader)
    {
        content = string.Empty;
        startLine = 1;
        openTagHeader = string.Empty;

        var openToken = "<" + tagName;
        var openIdx = source.IndexOf(openToken, StringComparison.OrdinalIgnoreCase);
        if (openIdx < 0) return false;

        var openEnd = source.IndexOf('>', openIdx);
        if (openEnd < 0) return false;

        openTagHeader = source.Substring(openIdx, openEnd - openIdx + 1);
        var closeToken = "</" + tagName + ">";
        var closeIdx = source.IndexOf(closeToken, openEnd + 1, StringComparison.OrdinalIgnoreCase);
        if (closeIdx < 0) return false;

        startLine = CountLines(source, openEnd + 1);
        content = source.Substring(openEnd + 1, closeIdx - openEnd - 1);
        return true;
    }

    private static string? ExtractAttributeValue(string tagHeader, string attrName)
    {
        var key = attrName + "=";
        var idx = tagHeader.IndexOf(key, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return null;
        var start = idx + key.Length;
        if (start >= tagHeader.Length) return null;
        var quote = tagHeader[start];
        if (quote != '"' && quote != '\'') return null;
        var end = tagHeader.IndexOf(quote, start + 1);
        if (end < 0) return null;
        return tagHeader.Substring(start + 1, end - start - 1);
    }

    private static WowTemplateElement? ParseTemplate(string raw, int baseLine, List<WowDiagnostic> diagnostics)
    {
        var pos = 0;
        var stack = new Stack<WowTemplateElement>();
        WowTemplateElement? root = null;

        while (pos < raw.Length)
        {
            var lt = raw.IndexOf('<', pos);
            if (lt < 0)
            {
                var trailing = DecodeEntities(raw.Substring(pos).Trim());
                if (trailing.Length > 0 && stack.Count > 0)
                {
                    stack.Peek().TextContent = (stack.Peek().TextContent ?? string.Empty) + trailing;
                }
                break;
            }

            if (lt > pos && stack.Count > 0)
            {
                var text = DecodeEntities(raw.Substring(pos, lt - pos).Trim());
                if (text.Length > 0)
                {
                    stack.Peek().TextContent = (stack.Peek().TextContent ?? string.Empty) + text;
                }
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
                diagnostics.Add(new WowDiagnostic("WOW004", "Unclosed template tag.", WowDiagnosticSeverity.Error, baseLine + CountLines(raw, lt) - 1, 1));
                break;
            }

            var inside = raw.Substring(lt + 1, gt - lt - 1).Trim();
            var line = baseLine + CountLines(raw, lt) - 1;
            pos = gt + 1;

            if (inside.Length == 0) continue;

            if (inside[0] == '/')
            {
                var closingTag = inside.Substring(1).Trim();
                if (stack.Count == 0 || !string.Equals(stack.Peek().Tag, closingTag, StringComparison.OrdinalIgnoreCase))
                {
                    diagnostics.Add(new WowDiagnostic("WOW005", $"Mismatched closing tag '</{closingTag}>'.", WowDiagnosticSeverity.Error, line, 1, closingTag.Length + 3));
                }
                else
                {
                    stack.Pop();
                }
                continue;
            }

            var selfClosing = inside.EndsWith('/');
            if (selfClosing) inside = inside.Substring(0, inside.Length - 1).Trim();

            var elem = ParseOpenTag(inside, line);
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
                diagnostics.Add(new WowDiagnostic("WOW006", "Template must have a single root element.", WowDiagnosticSeverity.Warning, line, 1, elem.Tag.Length));
            }

            if (!selfClosing) stack.Push(elem);
        }

        if (stack.Count > 0)
        {
            var unclosed = stack.Peek();
            diagnostics.Add(new WowDiagnostic("WOW007", $"Unclosed element '<{unclosed.Tag}>'.", WowDiagnosticSeverity.Error, unclosed.Line, 1, unclosed.Tag.Length + 2));
        }

        return root;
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

    private static WowTemplateElement ParseOpenTag(string inside, int line)
    {
        var i = 0;
        while (i < inside.Length && !char.IsWhiteSpace(inside[i])) i++;
        var tag = inside.Substring(0, i);
        var elem = new WowTemplateElement(tag, line);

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
                    elem.Attributes[attrName] = inside.Substring(valStart, i - valStart);
                    if (i < inside.Length) i++;
                }
                else if (i < inside.Length && inside[i] == '{')
                {
                    var valStart = i;
                    var depth = 0;
                    while (i < inside.Length)
                    {
                        if (inside[i] == '{') depth++;
                        else if (inside[i] == '}') { depth--; if (depth == 0) { i++; break; } }
                        i++;
                    }
                    elem.Attributes[attrName] = inside.Substring(valStart, i - valStart);
                }
            }
            else
            {
                elem.Attributes[attrName] = "true";
            }
        }

        return elem;
    }

    private static void ParseCssRules(string css, int baseLine, List<WowCssRule> rules, List<WowDiagnostic> diagnostics)
    {
        var pos = 0;
        ParseCssBlock(css, ref pos, string.Empty, baseLine, rules, diagnostics);
    }

    private static void ParseCssBlock(string css, ref int pos, string parentSelector, int baseLine, List<WowCssRule> rules, List<WowDiagnostic> diagnostics)
    {
        WowCssRule? currentRule = null;
        if (parentSelector.Length > 0)
        {
            currentRule = new WowCssRule(parentSelector, baseLine + CountLines(css, pos) - 1);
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
            var line = baseLine + CountLines(css, start) - 1;
            var braceDepth = 0;
            while (pos < css.Length)
            {
                var c = css[pos];
                if (c == '{' && braceDepth == 0)
                {
                    var prefix = css.Substring(start, pos - start).Trim();
                    // Check if '{' is actually a {token.*} interpolation inside a property value!
                    var colonIdx = prefix.IndexOf(':');
                    if (colonIdx > 0 && !prefix.Contains('&') && !prefix.StartsWith('.'))
                    {
                        braceDepth++;
                        pos++;
                        continue;
                    }

                    pos++; // consume '{'
                    var resolvedSelector = ResolveSelector(parentSelector, prefix);
                    ParseCssBlock(css, ref pos, resolvedSelector, baseLine, rules, diagnostics);
                    break;
                }

                if (c == '{') braceDepth++;
                else if (c == '}' && braceDepth > 0) braceDepth--;
                else if ((c == ';' || c == '}') && braceDepth == 0)
                {
                    var declText = css.Substring(start, pos - start).Trim();
                    if (c == ';') pos++;
                    if (declText.Length > 0)
                    {
                        var colon = declText.IndexOf(':');
                        if (colon > 0 && currentRule != null)
                        {
                            var prop = declText.Substring(0, colon).Trim();
                            var val = declText.Substring(colon + 1).Trim();
                            currentRule.Declarations.Add(new WowCssDeclaration(prop, val, line));
                        }
                        else if (currentRule != null)
                        {
                            diagnostics.Add(new WowDiagnostic("WOW008", $"Invalid CSS declaration '{declText}'.", WowDiagnosticSeverity.Warning, line, 1, declText.Length));
                        }
                    }
                    break;
                }
                pos++;
            }
        }
    }

    private static string ResolveSelector(string parent, string child)
    {
        if (string.IsNullOrEmpty(parent)) return child;
        if (child.Contains('&')) return child.Replace("&", parent);
        return parent + " " + child;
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

    private static int CountLines(string text, int index)
    {
        var line = 1;
        var max = Math.Min(index, text.Length);
        for (var i = 0; i < max; i++)
        {
            if (text[i] == '\n') line++;
        }
        return line;
    }
}
