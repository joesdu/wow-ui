using System.Text;
using WowUI.Compiler.Core;

namespace WowUI.LanguageServer;

/// <summary>
/// Section-aware, zero-reflection, Native AOT-safe formatter for <c>.wowui</c> single-file components.
/// Supports LSP <c>textDocument/formatting</c>, <c>textDocument/rangeFormatting</c>, and
/// <c>textDocument/onTypeFormatting</c> (triggered automatically on <c>;</c>, <c>}</c>, and <c>\n</c>).
/// Formats top-level directives, C# <c>&lt;script&gt;</c> / <c>@component</c> statements, XML/JSX templates,
/// and <c>&lt;style&gt;</c> CSS/LESS blocks while preserving strings, comments, generics, and original EOLs.
/// </summary>
internal static class WowUiFormatter
{
    private enum SectionMode
    {
        TopLevel = 0,
        CSharp = 1,
        Template = 2,
        Style = 3
    }

    public static IReadOnlyList<LspTextEdit> FormatDocument(
        IncrementalTextBuffer buffer,
        WowUiDocument ast,
        LspFormattingOptions options)
    {
        var lines = SplitLines(buffer.Text);
        if (lines.Count == 0) return [];
        var formatted = ComputeFormattedLines(lines, buffer.Text, ast, options);
        return DiffLinesToEdits(lines, formatted, startLine: 0, endLine: lines.Count - 1);
    }

    public static IReadOnlyList<LspTextEdit> FormatRange(
        IncrementalTextBuffer buffer,
        WowUiDocument ast,
        LspRange range,
        LspFormattingOptions options)
    {
        var lines = SplitLines(buffer.Text);
        if (lines.Count == 0) return [];
        var startLine = Math.Clamp(range.Start.Line, 0, lines.Count - 1);
        var endLine = Math.Clamp(range.End.Line, startLine, lines.Count - 1);
        var formatted = ComputeFormattedLines(lines, buffer.Text, ast, options);
        return DiffLinesToEdits(lines, formatted, startLine, endLine);
    }

    public static IReadOnlyList<LspTextEdit> FormatOnType(
        IncrementalTextBuffer buffer,
        WowUiDocument ast,
        LspPosition position,
        string ch,
        LspFormattingOptions options)
    {
        var lines = SplitLines(buffer.Text);
        if (lines.Count == 0) return [];

        var cursorLine = Math.Clamp(position.Line, 0, lines.Count - 1);
        var formatted = ComputeFormattedLines(lines, buffer.Text, ast, options);

        if (ch == ";")
        {
            // Format current statement line (and immediately preceding blank/indent mismatch if needed)
            return DiffLinesToEdits(lines, formatted, cursorLine, cursorLine);
        }

        if (ch == "}")
        {
            // Format from the matching opening `{` line through the closing `}` line
            var openLine = FindMatchingOpeningBraceLine(lines, cursorLine);
            var startLine = openLine >= 0 ? openLine : cursorLine;
            return DiffLinesToEdits(lines, formatted, startLine, cursorLine);
        }

        if (ch is "\n" or "\r\n")
        {
            // Format the just-finished previous line and align the new line's leading indentation if non-empty
            var prevLine = Math.Max(0, cursorLine - 1);
            var endLine = !string.IsNullOrWhiteSpace(lines[cursorLine]) ? cursorLine : prevLine;
            return DiffLinesToEdits(lines, formatted, prevLine, endLine);
        }

        return DiffLinesToEdits(lines, formatted, cursorLine, cursorLine);
    }

    private static List<string> ComputeFormattedLines(
        List<string> rawLines,
        string fullSource,
        WowUiDocument ast,
        LspFormattingOptions options)
    {
        var tabSize = Math.Clamp(options.TabSize > 0 ? options.TabSize : 4, 1, 8);
        var indentUnit = options.InsertSpaces ? new string(' ', tabSize) : "\t";

        var result = new List<string>(rawLines.Count);
        var mode = SectionMode.TopLevel;
        var indentLevel = 0;
        var csharpBraceDepth = 0;
        var inReturnParen = false;
        var inBlockComment = false;
        var templateBaseIndent = 0;
        var templateDepth = 0;
        var styleBaseIndent = 0;
        var styleDepth = 0;

        // Track top-level return template line in C+D files
        var returnTemplateLine = -1;
        if (WowUiLanguageService.TryFindReturnTemplateStart(fullSource, ast, out var retStartOffset))
        {
            returnTemplateLine = ComputeLineOfOffset(fullSource, retStartOffset);
        }

        var inMultiLineVerbatimString = false;
        var multiLineRawQuoteCount = 0;

        for (var i = 0; i < rawLines.Count; i++)
        {
            var raw = rawLines[i];
            var trimmed = raw.Trim();

            // Preserve interior lines of multi-line raw ("""...""") and verbatim (@"...") string literals untouched!
            if (multiLineRawQuoteCount >= 3)
            {
                result.Add(raw);
                if (ClosesRawStringOnLine(raw, multiLineRawQuoteCount))
                {
                    multiLineRawQuoteCount = 0;
                }
                continue;
            }

            if (inMultiLineVerbatimString)
            {
                result.Add(raw);
                if (ClosesVerbatimStringOnLine(raw, out var resumeOffset))
                {
                    inMultiLineVerbatimString = false;
                    if (resumeOffset < raw.Length)
                    {
                        var tailNet = CountNetBraces(raw[resumeOffset..], out var tailComment, out _, out var tailVerbatim, out var tailRawQuotes);
                        if (tailComment) inBlockComment = true;
                        if (tailVerbatim) inMultiLineVerbatimString = true;
                        if (tailRawQuotes >= 3) multiLineRawQuoteCount = tailRawQuotes;
                        if (mode == SectionMode.CSharp)
                        {
                            indentLevel = Math.Max(0, indentLevel + tailNet);
                            csharpBraceDepth = Math.Max(0, csharpBraceDepth + tailNet);
                        }
                    }
                }
                continue;
            }

            if (trimmed.Length == 0)
            {
                result.Add(string.Empty);
                continue;
            }

            // Preserve block comment interiors verbatim (only trim trailing spaces)
            if (inBlockComment)
            {
                result.Add(raw.TrimEnd());
                if (trimmed.Contains("*/", StringComparison.Ordinal))
                {
                    inBlockComment = false;
                }
                continue;
            }

            // Section boundary transitions
            if (mode is SectionMode.TopLevel or SectionMode.CSharp)
            {
                if (trimmed.StartsWith("<script", StringComparison.OrdinalIgnoreCase) && trimmed.Contains('>'))
                {
                    result.Add(trimmed);
                    mode = SectionMode.CSharp;
                    indentLevel = 0;
                    csharpBraceDepth = 0;
                    continue;
                }
                if (trimmed.StartsWith("</script>", StringComparison.OrdinalIgnoreCase))
                {
                    result.Add("</script>");
                    mode = SectionMode.TopLevel;
                    indentLevel = 0;
                    csharpBraceDepth = 0;
                    continue;
                }
                if (trimmed.StartsWith("<template", StringComparison.OrdinalIgnoreCase) && trimmed.Contains('>'))
                {
                    result.Add(trimmed);
                    mode = SectionMode.Template;
                    templateBaseIndent = 1;
                    templateDepth = 0;
                    continue;
                }
                if (trimmed.StartsWith("<style", StringComparison.OrdinalIgnoreCase) && trimmed.Contains('>'))
                {
                    result.Add(trimmed);
                    mode = SectionMode.Style;
                    styleBaseIndent = 0;
                    styleDepth = 0;
                    continue;
                }
            }

            if (mode == SectionMode.Template && trimmed.StartsWith("</template>", StringComparison.OrdinalIgnoreCase))
            {
                result.Add("</template>");
                mode = SectionMode.TopLevel;
                templateDepth = 0;
                continue;
            }

            if (mode == SectionMode.Style && trimmed.StartsWith("</style>", StringComparison.OrdinalIgnoreCase))
            {
                result.Add("</style>");
                mode = SectionMode.TopLevel;
                styleDepth = 0;
                continue;
            }

            // Detect C+D `@component Name(...) {` entry
            if (mode == SectionMode.TopLevel && trimmed.StartsWith("@component", StringComparison.Ordinal))
            {
                var normalizedHeader = FormatDirectiveLine(trimmed);
                result.Add(normalizedHeader);
                var delta = CountNetBraces(normalizedHeader, out _, out _);
                if (delta > 0)
                {
                    mode = SectionMode.CSharp;
                    csharpBraceDepth = delta;
                    indentLevel = delta;
                }
                continue;
            }

            // Detect C+D top-level `return (` transition from CSharp -> Template
            if (mode == SectionMode.CSharp &&
                csharpBraceDepth == 1 &&
                (i == returnTemplateLine || IsTopLevelReturnViewLine(trimmed)))
            {
                var normRet = FormatCSharpLine(trimmed);
                result.Add(RepeatIndent(indentUnit, 1) + normRet);
                if (!trimmed.EndsWith(");", StringComparison.Ordinal) && !trimmed.EndsWith(';'))
                {
                    mode = SectionMode.Template;
                    inReturnParen = true;
                    templateBaseIndent = 2;
                    templateDepth = 0;
                }
                continue;
            }

            // Detect C+D `return (...)` closing `);` transitioning back to CSharp
            if (mode == SectionMode.Template && inReturnParen &&
                (trimmed == ");" || trimmed == ")" || trimmed.StartsWith(");", StringComparison.Ordinal)))
            {
                result.Add(RepeatIndent(indentUnit, 1) + trimmed);
                inReturnParen = false;
                mode = SectionMode.CSharp;
                templateDepth = 0;
                continue;
            }

            switch (mode)
            {
                case SectionMode.TopLevel:
                    {
                        if (trimmed.StartsWith('@'))
                        {
                            result.Add(FormatDirectiveLine(trimmed));
                        }
                        else if (trimmed.StartsWith("<style", StringComparison.OrdinalIgnoreCase))
                        {
                            result.Add(trimmed);
                            mode = SectionMode.Style;
                            styleBaseIndent = 0;
                            styleDepth = 0;
                        }
                        else
                        {
                            result.Add(trimmed);
                        }
                        break;
                    }

                case SectionMode.CSharp:
                    {
                        var leadingCloses = CountLeadingChar(trimmed, '}');
                        var lineIndent = Math.Max(0, indentLevel - leadingCloses);
                        if (trimmed.StartsWith("case ", StringComparison.Ordinal) ||
                            trimmed.StartsWith("default:", StringComparison.Ordinal))
                        {
                            lineIndent = Math.Max(0, lineIndent - 1);
                        }

                        var netBraces = CountNetBraces(trimmed, out var startsComment, out _, out var opensVerbatim, out var opensRawQuotes);
                        var opensMultiLineString = opensVerbatim || opensRawQuotes >= 3;

                        var formattedCs = trimmed.StartsWith("//", StringComparison.Ordinal)
                                          || trimmed.StartsWith("/*", StringComparison.Ordinal)
                                          || opensMultiLineString
                            ? trimmed
                            : FormatCSharpLine(trimmed);

                        result.Add(RepeatIndent(indentUnit, lineIndent) + formattedCs);

                        if (startsComment) inBlockComment = true;
                        if (opensVerbatim) inMultiLineVerbatimString = true;
                        if (opensRawQuotes >= 3) multiLineRawQuoteCount = opensRawQuotes;
                        indentLevel = Math.Max(0, indentLevel + netBraces);
                        csharpBraceDepth = Math.Max(0, csharpBraceDepth + netBraces);
                        if (csharpBraceDepth == 0 && ast.SyntaxKind == WowComponentSyntaxKind.ComponentDeclaration)
                        {
                            mode = SectionMode.TopLevel;
                        }
                        break;
                    }

                case SectionMode.Template:
                    {
                        var dedentBefore = ComputeTemplateLeadingDedent(trimmed);
                        var lineIndent = Math.Max(0, templateBaseIndent + templateDepth - dedentBefore);
                        var formattedTpl = FormatTemplateLine(trimmed);
                        result.Add(RepeatIndent(indentUnit, lineIndent) + formattedTpl);

                        var delta = ComputeTemplateDepthDelta(trimmed);
                        templateDepth = Math.Max(0, templateDepth + delta);
                        break;
                    }

                case SectionMode.Style:
                    {
                        var leadingCloses = CountLeadingChar(trimmed, '}');
                        var lineIndent = Math.Max(0, styleBaseIndent + styleDepth - leadingCloses);
                        var formattedCss = trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith("/*", StringComparison.Ordinal)
                            ? trimmed
                            : FormatStyleLine(trimmed);
                        result.Add(RepeatIndent(indentUnit, lineIndent) + formattedCss);

                        var netBraces = CountNetBraces(trimmed, out var startsComment, out _);
                        if (startsComment) inBlockComment = true;
                        styleDepth = Math.Max(0, styleDepth + netBraces);
                        break;
                    }
            }
        }

        return result;
    }

    private static string FormatDirectiveLine(string trimmed)
    {
        if (trimmed.StartsWith("@import", StringComparison.Ordinal))
        {
            var rest = trimmed["@import".Length..].Trim();
            var eq = FindUnquotedChar(rest, '=');
            if (eq > 0)
            {
                var left = rest[..eq].Trim();
                var right = rest[(eq + 1)..].Trim();
                return $"@import {left} = {right}";
            }
            return "@import " + rest;
        }

        if (trimmed.StartsWith("@using", StringComparison.Ordinal))
        {
            var rest = trimmed["@using".Length..].Trim();
            var eq = FindUnquotedChar(rest, '=');
            if (eq > 0)
            {
                var left = rest[..eq].Trim();
                var right = rest[(eq + 1)..].Trim();
                return $"@using {left} = {right}";
            }
            return "@using " + rest;
        }

        if (trimmed.StartsWith("@namespace", StringComparison.Ordinal))
        {
            return "@namespace " + trimmed["@namespace".Length..].Trim();
        }

        if (trimmed.StartsWith("@inherits", StringComparison.Ordinal))
        {
            return "@inherits " + trimmed["@inherits".Length..].Trim();
        }

        if (trimmed.StartsWith("@param", StringComparison.Ordinal))
        {
            return "@param " + FormatCSharpLine(trimmed["@param".Length..].Trim());
        }

        if (trimmed.StartsWith("@component", StringComparison.Ordinal))
        {
            var rest = trimmed["@component".Length..].Trim();
            return "@component " + FormatCSharpLine(rest);
        }

        return trimmed;
    }

    /// <summary>
    /// Formats a single C# statement/member line: normalizes spacing around binary operators, commas,
    /// control-flow keywords (<c>if (</c>, <c>for (</c>, <c>foreach (</c>, <c>while (</c>, <c>switch (</c>),
    /// auto-property accessors (<c>{ get; set; }</c>), and <c>=&gt;</c> arrows without ever altering
    /// string literals, char literals, comments, or generic angle brackets.
    /// </summary>
    internal static string FormatCSharpLine(string line)
    {
        if (string.IsNullOrEmpty(line)) return line;

        var sb = new StringBuilder(line.Length + 12);
        var i = 0;
        var len = line.Length;
        var angleDepth = 0;

        while (i < len)
        {
            var c = line[i];

            // Line comment -> copy rest verbatim (trimmed right)
            if (c == '/' && i + 1 < len && line[i + 1] == '/')
            {
                EnsureSingleSpaceBeforeComment(sb);
                sb.Append(line.AsSpan(i).TrimEnd());
                break;
            }

            // Block comment
            if (c == '/' && i + 1 < len && line[i + 1] == '*')
            {
                var end = line.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0)
                {
                    sb.Append(line.AsSpan(i));
                    break;
                }
                sb.Append(line.AsSpan(i, end - i + 2));
                i = end + 2;
                continue;
            }

            // Verbatim / interpolated / raw / regular string or char literal -> copy completely verbatim via WowUiLexer!
            if (c is '"' or '@' or '$')
            {
                var start = i;
                if (WowUiLexer.TrySkipCSharpStringLiteral(line, ref i, len))
                {
                    sb.Append(line.AsSpan(start, i - start));
                    continue;
                }
            }

            if (c == '\'')
            {
                var start = i;
                WowUiLexer.SkipCSharpCharLiteral(line, ref i, len);
                sb.Append(line.AsSpan(start, i - start));
                continue;
            }

            // Collapse multiple spaces/tabs to single space
            if (c is ' ' or '\t')
            {
                if (sb.Length > 0 && sb[^1] != ' ' && sb[^1] != '(' && sb[^1] != '[' && sb[^1] != '.')
                {
                    sb.Append(' ');
                }
                while (i < len && (line[i] == ' ' || line[i] == '\t')) i++;
                continue;
            }

            // Control-flow keyword followed immediately by `(` -> insert space (`if(` -> `if (`)
            if (c == '(')
            {
                var kw = GetTrailingWord(sb);
                if (kw is "if" or "for" or "foreach" or "while" or "switch" or "catch" or "lock" or "using" or "return")
                {
                    EnsureTrailingSpace(sb);
                }
                else
                {
                    TrimTrailingSpace(sb);
                }
                sb.Append('(');
                i++;
                while (i < len && (line[i] == ' ' || line[i] == '\t')) i++;
                continue;
            }

            if (c == ')')
            {
                TrimTrailingSpace(sb);
                sb.Append(')');
                i++;
                continue;
            }

            // Comma -> no space before, single space after
            if (c == ',')
            {
                TrimTrailingSpace(sb);
                sb.Append(',');
                i++;
                while (i < len && (line[i] == ' ' || line[i] == '\t')) i++;
                if (i < len && line[i] != ')' && line[i] != ']' && line[i] != '}')
                {
                    sb.Append(' ');
                }
                continue;
            }

            // Semicolon -> no space before; single space after if more tokens follow on same line (e.g. `{ get; set; }`, `for (int i = 0; i < n; i++)`)
            if (c == ';')
            {
                TrimTrailingSpace(sb);
                sb.Append(';');
                i++;
                while (i < len && (line[i] == ' ' || line[i] == '\t')) i++;
                if (i < len && line[i] != ')' && line[i] != ';')
                {
                    sb.Append(' ');
                }
                continue;
            }

            // `{` and `}` spacing on single-line blocks like `{ get; set; }` or `if (x) {`
            if (c == '{')
            {
                if (sb.Length > 0 && sb[^1] != ' ' && sb[^1] != '(' && sb[^1] != '[')
                {
                    sb.Append(' ');
                }
                sb.Append('{');
                i++;
                while (i < len && (line[i] == ' ' || line[i] == '\t')) i++;
                if (i < len && line[i] != '}')
                {
                    sb.Append(' ');
                }
                continue;
            }

            if (c == '}')
            {
                if (sb.Length > 0 && sb[^1] != '{' && sb[^1] != ' ')
                {
                    sb.Append(' ');
                }
                sb.Append('}');
                i++;
                continue;
            }

            // Multi-char operators: `=>`, `==`, `!=`, `<=`, `>=`, `&&`, `||`, `??=`, `??`, `+=`, `-=`, `*=`, `/=`, `%=`, `++`, `--`, `?.`
            if (TryMatchCompoundOperator(line, i, out var op, out var surroundWithSpaces))
            {
                if (surroundWithSpaces)
                {
                    EnsureTrailingSpace(sb);
                    sb.Append(op);
                    i += op.Length;
                    while (i < len && (line[i] == ' ' || line[i] == '\t')) i++;
                    if (i < len) sb.Append(' ');
                }
                else
                {
                    if (op is "++" or "--" or "?.")
                    {
                        TrimTrailingSpace(sb);
                    }
                    sb.Append(op);
                    i += op.Length;
                }
                continue;
            }

            // Single `=` assignment
            if (c == '=')
            {
                EnsureTrailingSpace(sb);
                sb.Append('=');
                i++;
                while (i < len && (line[i] == ' ' || line[i] == '\t')) i++;
                if (i < len) sb.Append(' ');
                continue;
            }

            // Track `<` / `>` generics vs comparison operators
            if (c == '<')
            {
                if (LooksLikeGenericOpen(line, i))
                {
                    angleDepth++;
                    TrimTrailingSpace(sb);
                    sb.Append('<');
                    i++;
                    while (i < len && (line[i] == ' ' || line[i] == '\t')) i++;
                    continue;
                }
                EnsureTrailingSpace(sb);
                sb.Append('<');
                i++;
                while (i < len && (line[i] == ' ' || line[i] == '\t')) i++;
                if (i < len) sb.Append(' ');
                continue;
            }

            if (c == '>')
            {
                if (angleDepth > 0)
                {
                    angleDepth--;
                    TrimTrailingSpace(sb);
                    sb.Append('>');
                    i++;
                    continue;
                }
                EnsureTrailingSpace(sb);
                sb.Append('>');
                i++;
                while (i < len && (line[i] == ' ' || line[i] == '\t')) i++;
                if (i < len) sb.Append(' ');
                continue;
            }

            // Binary `+`, `-`, `*`, `/` (skip unary `-1`, scientific `1e-5`, pointer `*`, etc.)
            if ((c == '+' || c == '-' || c == '*' || c == '/') && IsBinaryOperatorPosition(sb))
            {
                EnsureTrailingSpace(sb);
                sb.Append(c);
                i++;
                while (i < len && (line[i] == ' ' || line[i] == '\t')) i++;
                if (i < len) sb.Append(' ');
                continue;
            }

            // Dot `.` -> never space before or after
            if (c == '.')
            {
                TrimTrailingSpace(sb);
                sb.Append('.');
                i++;
                while (i < len && (line[i] == ' ' || line[i] == '\t')) i++;
                continue;
            }

            sb.Append(c);
            i++;
        }

        return sb.ToString().TrimEnd();
    }

    private static string FormatStyleLine(string trimmed)
    {
        // Rule header ending with `{`: ensure single space before `{`
        if (trimmed.EndsWith('{'))
        {
            var before = trimmed[..^1].TrimEnd();
            return before.Length > 0 ? before + " {" : "{";
        }

        // Property declaration `prop: value;` or LESS `@var: value;` (avoid breaking `&:hover` or `a:focus` selectors)
        if (trimmed.EndsWith(';') || (trimmed.Contains(':') && !trimmed.StartsWith('&') && !trimmed.StartsWith('.') && !trimmed.StartsWith('#')))
        {
            var colon = FindUnquotedChar(trimmed, ':');
            if (colon > 0 && colon + 1 < trimmed.Length && trimmed[colon + 1] != ':')
            {
                var left = trimmed[..colon].Trim();
                var right = trimmed[(colon + 1)..].Trim();
                if (!left.Contains('{') && !left.Contains(' '))
                {
                    return $"{left}: {right}";
                }
            }
        }

        return trimmed;
    }

    private static string FormatTemplateLine(string trimmed)
    {
        if (trimmed.StartsWith("@if", StringComparison.Ordinal) ||
            trimmed.StartsWith("@else", StringComparison.Ordinal) ||
            trimmed.StartsWith("@for", StringComparison.Ordinal) ||
            trimmed.StartsWith("@switch", StringComparison.Ordinal))
        {
            return FormatCSharpLine(trimmed);
        }
        return trimmed;
    }

    private static int ComputeTemplateLeadingDedent(string trimmed)
    {
        if (trimmed.StartsWith('}')) return 1;
        if (trimmed.StartsWith("</", StringComparison.Ordinal)) return 1;
        if (trimmed.StartsWith("@case ", StringComparison.Ordinal) || trimmed.StartsWith("@default:", StringComparison.Ordinal)) return 0;
        return 0;
    }

    private static int ComputeTemplateDepthDelta(string trimmed)
    {
        var delta = 0;

        // Control-flow braces (`@if (...) {`, `}`, `@else {`)
        if (trimmed.StartsWith("@if", StringComparison.Ordinal) ||
            trimmed.StartsWith("@else", StringComparison.Ordinal) ||
            trimmed.StartsWith("@for", StringComparison.Ordinal) ||
            trimmed.StartsWith("@switch", StringComparison.Ordinal) ||
            trimmed.StartsWith('}'))
        {
            delta += CountNetBraces(trimmed, out _, out _);
            return delta;
        }

        // Count opening vs closing tags outside strings and `{...}` expressions
        var braceDepth = 0;
        var inQuote = '\0';
        for (var i = 0; i < trimmed.Length; i++)
        {
            var c = trimmed[i];
            if (inQuote != '\0')
            {
                if (c == '\\' && i + 1 < trimmed.Length) { i++; continue; }
                if (c == inQuote) inQuote = '\0';
                continue;
            }
            if (c == '{') { braceDepth++; continue; }
            if (c == '}' && braceDepth > 0) { braceDepth--; continue; }
            if (braceDepth > 0) continue;
            if (c is '"' or '\'') { inQuote = c; continue; }

            if (c == '<')
            {
                if (i + 1 < trimmed.Length && trimmed[i + 1] == '/')
                {
                    delta--;
                }
                else if (i + 1 < trimmed.Length && trimmed[i + 1] != '!')
                {
                    // Find matching `>` for this tag to check whether it's self-closing `/>`
                    var gt = FindTagClose(trimmed, i + 1);
                    if (gt > i)
                    {
                        var isSelfClosing = gt > 0 && trimmed[gt - 1] == '/';
                        if (!isSelfClosing)
                        {
                            delta++;
                        }
                        i = gt;
                    }
                    else
                    {
                        // Multi-line open tag without `>` on this line
                        delta++;
                    }
                }
            }
        }

        return delta;
    }

    private static int FindTagClose(string text, int start)
    {
        var braceDepth = 0;
        var inQuote = '\0';
        for (var i = start; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuote != '\0')
            {
                if (c == '\\' && i + 1 < text.Length) { i++; continue; }
                if (c == inQuote) inQuote = '\0';
                continue;
            }
            if (c == '{') { braceDepth++; continue; }
            if (c == '}' && braceDepth > 0) { braceDepth--; continue; }
            if (braceDepth > 0) continue;
            if (c is '"' or '\'') { inQuote = c; continue; }
            if (c == '>') return i;
        }
        return -1;
    }

    private static bool TryMatchCompoundOperator(string line, int pos, out string op, out bool surroundWithSpaces)
    {
        op = string.Empty;
        surroundWithSpaces = true;
        var rem = line.Length - pos;
        if (rem >= 3 && string.CompareOrdinal(line, pos, "??=", 0, 3) == 0)
        {
            op = "??=";
            return true;
        }
        if (rem >= 2)
        {
            var two = line.Substring(pos, 2);
            if (two is "=>" or "==" or "!=" or "<=" or ">=" or "&&" or "||" or "??" or "+=" or "-=" or "*=" or "/=" or "%=")
            {
                op = two;
                return true;
            }
            if (two is "++" or "--" or "?." or "::")
            {
                op = two;
                surroundWithSpaces = false;
                return true;
            }
        }
        return false;
    }

    private static bool LooksLikeGenericOpen(string line, int ltPos)
    {
        if (ltPos <= 0) return false;
        var prev = line[ltPos - 1];
        if (!WorkspaceSymbolIndex.IsIdentPart(prev)) return false;

        // Scan forward for a matching `>` with only type-like chars (`ident`, `,`, `?`, ` `, `[`, `]`, `.`, `<`, `>`)
        var depth = 1;
        for (var i = ltPos + 1; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '<') depth++;
            else if (c == '>')
            {
                depth--;
                if (depth == 0) return true;
            }
            else if (!(WorkspaceSymbolIndex.IsIdentPart(c) || c is ',' or ' ' or '?' or '.' or '[' or ']'))
            {
                return false;
            }
        }
        return false;
    }

    private static bool IsBinaryOperatorPosition(StringBuilder sb)
    {
        var idx = sb.Length - 1;
        while (idx >= 0 && sb[idx] == ' ') idx--;
        if (idx < 0) return false;
        var prev = sb[idx];
        return WorkspaceSymbolIndex.IsIdentPart(prev) || prev is ')' or ']' or '"' or '\'';
    }

    private static bool IsTopLevelReturnViewLine(string trimmed)
    {
        if (!trimmed.StartsWith("return", StringComparison.Ordinal)) return false;
        if (trimmed.Length <= 6 || WorkspaceSymbolIndex.IsIdentPart(trimmed[6])) return false;
        var after = trimmed[6..].TrimStart();
        return after.StartsWith('(') || after.StartsWith('<');
    }

    private static int CountNetBraces(string line, out bool opensBlockComment, out bool closesBlockComment)
        => CountNetBraces(line, out opensBlockComment, out closesBlockComment, out _, out _);

    private static int CountNetBraces(
        string line,
        out bool opensBlockComment,
        out bool closesBlockComment,
        out bool opensMultiLineVerbatim,
        out int opensMultiLineRawQuotes)
    {
        opensBlockComment = false;
        closesBlockComment = false;
        opensMultiLineVerbatim = false;
        opensMultiLineRawQuotes = 0;
        var net = 0;
        var len = line.Length;
        var i = 0;
        while (i < len)
        {
            var c = line[i];
            if (c == '/' && i + 1 < len && line[i + 1] == '/') break;
            if (c == '/' && i + 1 < len && line[i + 1] == '*')
            {
                var close = line.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (close < 0) { opensBlockComment = true; break; }
                i = close + 2;
                continue;
            }
            if (c == '*' && i + 1 < len && line[i + 1] == '/')
            {
                closesBlockComment = true;
                i += 2;
                continue;
            }
            if (c == '\'')
            {
                WowUiLexer.SkipCSharpCharLiteral(line, ref i, len);
                continue;
            }
            if (c is '"' or '@' or '$')
            {
                if (TryInspectStringOnSingleLine(line, ref i, len, out var unclosedVerbatim, out var unclosedRawQuotes))
                {
                    if (unclosedVerbatim)
                    {
                        opensMultiLineVerbatim = true;
                        break;
                    }
                    if (unclosedRawQuotes >= 3)
                    {
                        opensMultiLineRawQuotes = unclosedRawQuotes;
                        break;
                    }
                    continue;
                }
            }
            if (c == '{') net++;
            else if (c == '}') net--;
            i++;
        }
        return net;
    }

    private static bool TryInspectStringOnSingleLine(
        string line,
        ref int pos,
        int len,
        out bool unclosedVerbatim,
        out int unclosedRawQuotes)
    {
        unclosedVerbatim = false;
        unclosedRawQuotes = 0;

        var scan = pos;
        var isVerbatim = false;
        if (line[scan] == '@')
        {
            isVerbatim = true;
            scan++;
            while (scan < len && line[scan] == '$') scan++;
        }
        else if (line[scan] == '$')
        {
            while (scan < len && line[scan] == '$') scan++;
            if (scan < len && line[scan] == '@')
            {
                isVerbatim = true;
                scan++;
            }
        }

        if (scan >= len || line[scan] != '"')
        {
            return false;
        }

        var qStart = scan;
        while (scan < len && line[scan] == '"') scan++;
        var qCount = scan - qStart;

        if (!isVerbatim && qCount >= 3)
        {
            // Raw string literal: check if closed by >= qCount quotes on this same line
            var p = scan;
            while (p < len)
            {
                if (line[p] == '"')
                {
                    var run = 0;
                    while (p < len && line[p] == '"') { run++; p++; }
                    if (run >= qCount)
                    {
                        pos = p;
                        return true;
                    }
                }
                else
                {
                    p++;
                }
            }
            pos = len;
            unclosedRawQuotes = qCount;
            return true;
        }

        if (isVerbatim)
        {
            var p = qStart + 1;
            while (p < len)
            {
                if (line[p] == '"')
                {
                    if (p + 1 < len && line[p + 1] == '"') { p += 2; continue; }
                    pos = p + 1;
                    return true;
                }
                p++;
            }
            pos = len;
            unclosedVerbatim = true;
            return true;
        }

        return WowUiLexer.TrySkipCSharpStringLiteral(line, ref pos, len);
    }

    private static bool ClosesRawStringOnLine(string line, int requiredQuotes)
    {
        var i = 0;
        while (i < line.Length)
        {
            if (line[i] == '"')
            {
                var run = 0;
                while (i < line.Length && line[i] == '"') { run++; i++; }
                if (run >= requiredQuotes) return true;
            }
            else
            {
                i++;
            }
        }
        return false;
    }

    private static bool ClosesVerbatimStringOnLine(string line, out int afterCloseOffset)
    {
        var i = 0;
        while (i < line.Length)
        {
            if (line[i] == '"')
            {
                if (i + 1 < line.Length && line[i + 1] == '"') { i += 2; continue; }
                afterCloseOffset = i + 1;
                return true;
            }
            i++;
        }
        afterCloseOffset = line.Length;
        return false;
    }

    private static int FindMatchingOpeningBraceLine(List<string> lines, int closingLine)
    {
        var depth = 0;
        for (var i = closingLine; i >= 0; i--)
        {
            var net = CountNetBraces(lines[i], out _, out _);
            depth -= net;
            if (depth <= 0 && lines[i].Contains('{'))
            {
                return i;
            }
        }
        return -1;
    }

    private static int CountLeadingChar(string s, char ch)
    {
        var count = 0;
        for (var i = 0; i < s.Length && s[i] == ch; i++) count++;
        return count;
    }

    private static int FindUnquotedChar(string s, char target)
    {
        var inQuote = '\0';
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (inQuote != '\0')
            {
                if (c == '\\' && i + 1 < s.Length) { i++; continue; }
                if (c == inQuote) inQuote = '\0';
                continue;
            }
            if (c is '"' or '\'') { inQuote = c; continue; }
            if (c == target) return i;
        }
        return -1;
    }

    private static string GetTrailingWord(StringBuilder sb)
    {
        var end = sb.Length;
        while (end > 0 && sb[end - 1] == ' ') end--;
        var start = end;
        while (start > 0 && WorkspaceSymbolIndex.IsIdentPart(sb[start - 1])) start--;
        if (start >= end) return string.Empty;
        var chars = new char[end - start];
        sb.CopyTo(start, chars, 0, chars.Length);
        return new string(chars);
    }

    private static void EnsureTrailingSpace(StringBuilder sb)
    {
        if (sb.Length > 0 && sb[^1] != ' ' && sb[^1] != '(' && sb[^1] != '[')
        {
            sb.Append(' ');
        }
    }

    private static void EnsureSingleSpaceBeforeComment(StringBuilder sb)
    {
        if (sb.Length > 0 && sb[^1] != ' ')
        {
            sb.Append(' ');
        }
    }

    private static void TrimTrailingSpace(StringBuilder sb)
    {
        while (sb.Length > 0 && sb[^1] == ' ') sb.Length--;
    }

    private static string RepeatIndent(string unit, int level)
    {
        if (level <= 0) return string.Empty;
        if (level == 1) return unit;
        var sb = new StringBuilder(unit.Length * level);
        for (var i = 0; i < level; i++) sb.Append(unit);
        return sb.ToString();
    }

    private static int ComputeLineOfOffset(string text, int offset)
    {
        var line = 0;
        var limit = Math.Min(offset, text.Length);
        for (var i = 0; i < limit; i++)
        {
            if (text[i] == '\n') line++;
        }
        return line;
    }

    private static List<string> SplitLines(string text)
    {
        var list = new List<string>(64);
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                var len = i > start && text[i - 1] == '\r' ? i - start - 1 : i - start;
                list.Add(text.Substring(start, len));
                start = i + 1;
            }
        }
        if (start <= text.Length)
        {
            var len = text.Length > start && text[^1] == '\r' ? text.Length - start - 1 : text.Length - start;
            list.Add(text.Substring(start, len));
        }
        return list;
    }

    private static List<LspTextEdit> DiffLinesToEdits(
        List<string> originalLines,
        List<string> formattedLines,
        int startLine,
        int endLine)
    {
        var edits = new List<LspTextEdit>();
        var last = Math.Min(endLine, Math.Min(originalLines.Count, formattedLines.Count) - 1);
        for (var line = Math.Max(0, startLine); line <= last; line++)
        {
            if (!string.Equals(originalLines[line], formattedLines[line], StringComparison.Ordinal))
            {
                edits.Add(new LspTextEdit(
                    new LspRange(new LspPosition(line, 0), new LspPosition(line, originalLines[line].Length)),
                    formattedLines[line]));
            }
        }
        return edits;
    }
}
