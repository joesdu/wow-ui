using System.Text;
using WowUI.Compiler.Core;

namespace WowUI.LanguageServer;

/// <summary>
/// Implements modern IDE editor productivity features for <c>.wowui</c> files:
/// <list type="bullet">
///   <item><c>textDocument/documentHighlight</c>: highlights every occurrence of the symbol/CSS class/LESS variable under cursor.</item>
///   <item><c>textDocument/foldingRange</c>: folds directive imports, <c>@component</c>, <c>return (...)</c>, methods, template elements, and style blocks.</item>
///   <item><c>textDocument/prepareRename</c> &amp; <c>textDocument/rename</c> (<c>F2</c>): safe symbol &amp; CSS class rename across <c>&lt;script&gt;</c>, <c>&lt;template&gt;</c>, and <c>&lt;style&gt;</c>.</item>
///   <item>Extra Quick Fixes: <c>Generate event handler method</c> and <c>Organize @using directives</c>.</item>
/// </list>
/// </summary>
internal static class WowUiDocumentFeatures
{
    private static readonly HashSet<string> ReservedKeywords = new(StringComparer.Ordinal)
    {
        "public", "private", "protected", "internal", "static", "readonly", "sealed", "abstract",
        "virtual", "override", "async", "await", "class", "struct", "record", "interface", "enum",
        "void", "var", "string", "int", "long", "float", "double", "decimal", "bool", "byte", "char",
        "object", "if", "else", "for", "foreach", "while", "do", "switch", "case", "default",
        "return", "break", "continue", "throw", "try", "catch", "finally", "new", "this", "base",
        "true", "false", "null", "using", "namespace", "get", "set", "init", "ref", "out", "in",
        "div", "span", "text", "button", "input", "img", "path", "slot", "style", "template", "script"
    };

    public static IReadOnlyList<LspDocumentHighlight> GetDocumentHighlights(
        IncrementalTextBuffer buffer,
        IndexedWowDocument indexed,
        LspPosition position)
    {
        if (!TryExtractTokenUnderCursor(buffer, position, out var symbol, out var isCssClass, out var isLessVar, out _))
        {
            return [];
        }

        var ranges = FindOccurrencesInDocument(buffer, indexed, symbol, isCssClass, isLessVar);
        if (ranges.Count == 0) return [];

        var highlights = new LspDocumentHighlight[ranges.Count];
        for (var i = 0; i < ranges.Count; i++)
        {
            highlights[i] = new LspDocumentHighlight(ranges[i], Kind: 1);
        }
        return highlights;
    }

    public static LspPrepareRenameResult? PrepareRename(
        IncrementalTextBuffer buffer,
        IndexedWowDocument indexed,
        LspPosition position)
    {
        if (!TryExtractTokenUnderCursor(buffer, position, out var symbol, out var isCssClass, out var isLessVar, out var range))
        {
            return null;
        }

        var clean = isLessVar && symbol.StartsWith('@') ? symbol.Substring(1) : symbol;
        if (string.IsNullOrEmpty(clean) || ReservedKeywords.Contains(clean))
        {
            return null;
        }

        // Verify symbol has at least one occurrence inside this document
        var occurrences = FindOccurrencesInDocument(buffer, indexed, symbol, isCssClass, isLessVar);
        if (occurrences.Count == 0) return null;

        return new LspPrepareRenameResult(range, symbol);
    }

    public static LspWorkspaceEdit? Rename(
        string uri,
        IncrementalTextBuffer buffer,
        IndexedWowDocument indexed,
        LspPosition position,
        string newName)
    {
        if (string.IsNullOrWhiteSpace(newName)) return null;
        if (!TryExtractTokenUnderCursor(buffer, position, out var symbol, out var isCssClass, out var isLessVar, out _))
        {
            return null;
        }

        var trimmedNew = newName.Trim();
        if (isLessVar && !trimmedNew.StartsWith('@'))
        {
            trimmedNew = "@" + trimmedNew;
        }
        if (isCssClass && trimmedNew.StartsWith('.'))
        {
            trimmedNew = trimmedNew.Substring(1);
        }

        var checkIdent = isLessVar ? trimmedNew.Substring(1) : trimmedNew;
        if (string.IsNullOrEmpty(checkIdent) || ReservedKeywords.Contains(checkIdent))
        {
            return null;
        }

        if (!isCssClass && !CSharpCompletionEngine.IsValidIdentifier(checkIdent))
        {
            return null;
        }

        var ranges = FindOccurrencesInDocument(buffer, indexed, symbol, isCssClass, isLessVar);
        if (ranges.Count == 0) return null;

        var edits = new LspTextEdit[ranges.Count];
        for (var i = 0; i < ranges.Count; i++)
        {
            edits[i] = new LspTextEdit(ranges[i], trimmedNew);
        }

        var changes = new Dictionary<string, IReadOnlyList<LspTextEdit>>(StringComparer.Ordinal)
        {
            [uri] = edits
        };
        return new LspWorkspaceEdit(changes);
    }

    public static IReadOnlyList<LspFoldingRange> GetFoldingRanges(
        IncrementalTextBuffer buffer,
        WowUiDocument ast)
    {
        var ranges = new List<LspFoldingRange>(24);
        var seen = new HashSet<(int Start, int End)>();

        void AddFold(int startLine, int endLine, string? kind = null)
        {
            if (endLine > startLine && seen.Add((startLine, endLine)))
            {
                ranges.Add(new LspFoldingRange(startLine, endLine, kind));
            }
        }

        // 1. Consecutive @using / @import block at top of file
        var firstImportLine = int.MaxValue;
        var lastImportLine = -1;
        for (var i = 0; i < ast.UsingDirectives.Count; i++)
        {
            var ln = Math.Max(0, ast.UsingDirectives[i].Line - 1);
            if (ln < firstImportLine) firstImportLine = ln;
            if (ln > lastImportLine) lastImportLine = ln;
        }
        for (var i = 0; i < ast.Imports.Count; i++)
        {
            var ln = Math.Max(0, ast.Imports[i].Line - 1);
            if (ln < firstImportLine) firstImportLine = ln;
            if (ln > lastImportLine) lastImportLine = ln;
        }
        if (lastImportLine > firstImportLine)
        {
            AddFold(firstImportLine, lastImportLine, "imports");
        }

        // 2. Top-level sections from AST
        if (!ast.ComponentBodySpan.IsEmpty)
        {
            AddFold(Math.Max(0, ast.ComponentBodySpan.StartLine - 1), Math.Max(0, ast.ComponentBodySpan.EndLine - 1), "region");
        }
        if (!ast.ReturnSpan.IsEmpty)
        {
            AddFold(Math.Max(0, ast.ReturnSpan.StartLine - 1), Math.Max(0, ast.ReturnSpan.EndLine - 1), "region");
        }
        if (!ast.ScriptSpan.IsEmpty)
        {
            AddFold(Math.Max(0, ast.ScriptSpan.StartLine - 1), Math.Max(0, ast.ScriptSpan.EndLine - 1), "region");
        }
        if (!ast.TemplateSpan.IsEmpty)
        {
            AddFold(Math.Max(0, ast.TemplateSpan.StartLine - 1), Math.Max(0, ast.TemplateSpan.EndLine - 1), "region");
        }
        if (!ast.StyleSpan.IsEmpty)
        {
            AddFold(Math.Max(0, ast.StyleSpan.StartLine - 1), Math.Max(0, ast.StyleSpan.EndLine - 1), "region");
        }

        // 3. Multi-line template elements & control-flow blocks from AST
        CollectTemplateFolds(ast.TemplateRootNodes, AddFold);

        // 4. Multi-line `{ ... }` blocks and `/* ... */` comments across full source
        var text = buffer.Text;
        var braceStack = new Stack<int>(16);
        var line = 0;
        var inQuote = '\0';
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\n') { line++; continue; }

            if (inQuote != '\0')
            {
                if (c == '\\' && i + 1 < text.Length)
                {
                    if (text[i + 1] == '\n') line++;
                    i++;
                    continue;
                }
                if (c == inQuote) inQuote = '\0';
                continue;
            }

            if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                while (i < text.Length && text[i] != '\n') i++;
                if (i < text.Length && text[i] == '\n') line++;
                continue;
            }
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                var commentStartLine = line;
                i += 2;
                while (i + 1 < text.Length && !(text[i] == '*' && text[i + 1] == '/'))
                {
                    if (text[i] == '\n') line++;
                    i++;
                }
                AddFold(commentStartLine, line, "comment");
                i++;
                continue;
            }
            if (c == '"' || c == '\'') { inQuote = c; continue; }
            if (c == '{') braceStack.Push(line);
            else if (c == '}' && braceStack.Count > 0)
            {
                var startLine = braceStack.Pop();
                AddFold(startLine, line);
            }
        }

        return ranges;
    }

    /// <summary>
    /// Appends extra Quick Fix and Source CodeActions:
    /// (1) Generate missing event handler method for <c>onClick={MissingMethod}</c>;
    /// (2) Organize and deduplicate <c>@using</c> directives.
    /// </summary>
    public static void AppendExtraCodeActions(
        string uri,
        IncrementalTextBuffer buffer,
        IndexedWowDocument indexed,
        WorkspaceSymbolIndex workspace,
        LspRange range,
        List<LspCodeAction> actions,
        HashSet<string> seenTitles)
    {
        // 1. Generate missing event handler method if cursor is on `onXxx={HandlerName}`
        var lineText = buffer.GetLineText(range.Start.Line);
        if (TryFindUnresolvedEventHandlerAtLine(lineText, range.Start.Character, indexed, workspace, out var handlerName))
        {
            var insertEdit = CreateInsertMethodEdit(buffer, indexed, handlerName);
            if (insertEdit is not null)
            {
                var title = $"Generate event handler method '{handlerName}()'";
                if (seenTitles.Add(title))
                {
                    var changes = new Dictionary<string, IReadOnlyList<LspTextEdit>>(StringComparer.Ordinal)
                    {
                        [uri] = [insertEdit]
                    };
                    actions.Add(new LspCodeAction(title, Kind: "quickfix", Edit: new LspWorkspaceEdit(changes), IsPreferred: true));
                }
            }
        }

        // 2. Organize & sort @using directives when >= 2 directives exist and are unsorted or duplicated
        if (indexed.Ast.UsingDirectives.Count >= 2)
        {
            var organizeEdit = TryCreateOrganizeUsingsEdit(buffer, indexed);
            if (organizeEdit is not null)
            {
                const string title = "Organize and sort '@using' directives";
                if (seenTitles.Add(title))
                {
                    var changes = new Dictionary<string, IReadOnlyList<LspTextEdit>>(StringComparer.Ordinal)
                    {
                        [uri] = [organizeEdit]
                    };
                    actions.Add(new LspCodeAction(title, Kind: "source.organizeImports", Edit: new LspWorkspaceEdit(changes), IsPreferred: false));
                }
            }
        }
    }

    private static bool TryFindUnresolvedEventHandlerAtLine(
        string lineText,
        int col,
        IndexedWowDocument indexed,
        WorkspaceSymbolIndex workspace,
        out string handlerName)
    {
        handlerName = string.Empty;
        if (string.IsNullOrEmpty(lineText)) return false;

        var pos = Math.Clamp(col, 0, Math.Max(0, lineText.Length - 1));
        if (!WorkspaceSymbolIndex.IsIdentPart(lineText[pos]) && pos > 0 && WorkspaceSymbolIndex.IsIdentPart(lineText[pos - 1]))
        {
            pos--;
        }
        if (!WorkspaceSymbolIndex.IsIdentPart(lineText[pos])) return false;

        var start = pos;
        while (start > 0 && WorkspaceSymbolIndex.IsIdentPart(lineText[start - 1])) start--;
        var end = pos + 1;
        while (end < lineText.Length && WorkspaceSymbolIndex.IsIdentPart(lineText[end])) end++;
        var ident = lineText.Substring(start, end - start);
        if (string.IsNullOrEmpty(ident) || ReservedKeywords.Contains(ident)) return false;

        // Check preceded by `onXxx={` or `OnXxx={`
        var before = lineText.Substring(0, start).TrimEnd();
        if (!before.EndsWith('{')) return false;
        before = before.Substring(0, before.Length - 1).TrimEnd();
        if (!before.EndsWith('=')) return false;
        before = before.Substring(0, before.Length - 1).TrimEnd();

        var attrEnd = before.Length;
        var attrStart = attrEnd;
        while (attrStart > 0 && WorkspaceSymbolIndex.IsIdentPart(before[attrStart - 1])) attrStart--;
        if (attrStart >= attrEnd) return false;
        var attrName = before.Substring(attrStart, attrEnd - attrStart);
        if (!attrName.StartsWith("on", StringComparison.OrdinalIgnoreCase) || attrName.Length <= 2) return false;

        // Make sure method/member doesn't already exist on component or code-behind
        for (var i = 0; i < indexed.ScriptMembers.Count; i++)
        {
            if (string.Equals(indexed.ScriptMembers[i].Name, ident, StringComparison.Ordinal)) return false;
        }
        var cb = workspace.GetCodeBehindMembers(indexed);
        for (var i = 0; i < cb.Count; i++)
        {
            if (string.Equals(cb[i].Name, ident, StringComparison.Ordinal)) return false;
        }
        for (var i = 0; i < indexed.Params.Count; i++)
        {
            if (string.Equals(indexed.Params[i].Name, ident, StringComparison.Ordinal)) return false;
        }

        handlerName = ident;
        return true;
    }

    private static LspTextEdit? CreateInsertMethodEdit(
        IncrementalTextBuffer buffer,
        IndexedWowDocument indexed,
        string methodName)
    {
        var eol = buffer.Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var ast = indexed.Ast;

        if (ast.SyntaxKind == WowComponentSyntaxKind.ComponentDeclaration)
        {
            int insertLine;
            if (!ast.ReturnSpan.IsEmpty)
            {
                insertLine = Math.Max(0, ast.ReturnSpan.StartLine - 1);
            }
            else if (WowUiLanguageService.TryFindReturnTemplateStart(buffer.Text, ast, out var retOffset))
            {
                insertLine = buffer.GetPosition(retOffset).Line;
            }
            else
            {
                return null;
            }

            var indent = ExtractLeadingIndent(buffer.GetLineText(insertLine), fallback: "    ");
            var snippet = $"{indent}private void {methodName}(){eol}{indent}{{{eol}{indent}}}{eol}{eol}";
            var pos = new LspPosition(insertLine, 0);
            return new LspTextEdit(new LspRange(pos, pos), snippet);
        }

        if (!ast.ScriptSpan.IsEmpty)
        {
            var insertLine = Math.Max(0, ast.ScriptSpan.EndLine - 1);
            var prevLine = Math.Max(0, insertLine - 1);
            var indent = ExtractLeadingIndent(buffer.GetLineText(prevLine), fallback: "    ");
            var snippet = $"{indent}private void {methodName}(){eol}{indent}{{{eol}{indent}}}{eol}";
            var pos = new LspPosition(insertLine, 0);
            return new LspTextEdit(new LspRange(pos, pos), snippet);
        }

        return null;
    }

    private static string ExtractLeadingIndent(string lineText, string fallback)
    {
        if (string.IsNullOrEmpty(lineText)) return fallback;
        var len = 0;
        while (len < lineText.Length && (lineText[len] == ' ' || lineText[len] == '\t')) len++;
        return len > 0 ? lineText.Substring(0, len) : fallback;
    }

    private static LspTextEdit? TryCreateOrganizeUsingsEdit(
        IncrementalTextBuffer buffer,
        IndexedWowDocument indexed)
    {
        var usings = indexed.Ast.UsingDirectives;
        if (usings.Count < 2) return null;

        var firstLine = int.MaxValue;
        var lastLine = -1;
        var originalLines = new List<string>(usings.Count);
        for (var i = 0; i < usings.Count; i++)
        {
            var ln = Math.Max(0, usings[i].Line - 1);
            if (ln < firstLine) firstLine = ln;
            if (ln > lastLine) lastLine = ln;
            originalLines.Add(buffer.GetLineText(ln).Trim());
        }

        // Only organize contiguous `@using` blocks so we never overwrite interleaved `@namespace`/`@import` lines
        for (var ln = firstLine; ln <= lastLine; ln++)
        {
            var t = buffer.GetLineText(ln).Trim();
            if (t.Length > 0 && !t.StartsWith("@using", StringComparison.Ordinal))
            {
                return null;
            }
        }

        var normalized = new List<string>(usings.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < usings.Count; i++)
        {
            var u = usings[i];
            var formatted = u.IsAlias && !string.IsNullOrEmpty(u.Alias)
                ? $"@using {u.Alias} = {u.Target};"
                : u.IsStatic
                    ? $"@using static {u.Target};"
                    : $"@using {u.Target};";
            if (seen.Add(formatted))
            {
                normalized.Add(formatted);
            }
        }

        normalized.Sort(static (a, b) =>
        {
            var ga = GetUsingSortGroup(a);
            var gb = GetUsingSortGroup(b);
            var cmp = ga.CompareTo(gb);
            return cmp != 0 ? cmp : string.Compare(a, b, StringComparison.Ordinal);
        });

        // Check whether already cleanly organized
        var alreadyClean = normalized.Count == (lastLine - firstLine + 1);
        if (alreadyClean)
        {
            for (var i = 0; i < normalized.Count; i++)
            {
                if (!string.Equals(buffer.GetLineText(firstLine + i).Trim(), normalized[i], StringComparison.Ordinal))
                {
                    alreadyClean = false;
                    break;
                }
            }
        }
        if (alreadyClean) return null;

        var eol = buffer.Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var replacement = string.Join(eol, normalized);
        var endCol = buffer.GetLineText(lastLine).Length;
        return new LspTextEdit(
            new LspRange(new LspPosition(firstLine, 0), new LspPosition(lastLine, endCol)),
            replacement);
    }

    private static int GetUsingSortGroup(string line)
    {
        if (line.StartsWith("@using System", StringComparison.Ordinal)) return 0;
        if (line.StartsWith("@using WowUI", StringComparison.Ordinal)) return 1;
        if (line.Contains('=', StringComparison.Ordinal)) return 3;
        return 2;
    }

    private static void CollectTemplateFolds(List<WowTemplateNode> nodes, Action<int, int, string?> addFold)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            switch (nodes[i])
            {
                case WowTemplateElement el:
                    if (!el.Span.IsEmpty && el.Span.EndLine > el.Span.StartLine)
                    {
                        addFold(Math.Max(0, el.Span.StartLine - 1), Math.Max(0, el.Span.EndLine - 1), null);
                    }
                    if (el.ChildNodes.Count > 0) CollectTemplateFolds(el.ChildNodes, addFold);
                    break;
                case WowIfNode ifn:
                    if (!ifn.Span.IsEmpty && ifn.Span.EndLine > ifn.Span.StartLine)
                    {
                        addFold(Math.Max(0, ifn.Span.StartLine - 1), Math.Max(0, ifn.Span.EndLine - 1), null);
                    }
                    for (var b = 0; b < ifn.Branches.Count; b++) CollectTemplateFolds(ifn.Branches[b].Body, addFold);
                    break;
                case WowForNode fn:
                    if (!fn.Span.IsEmpty && fn.Span.EndLine > fn.Span.StartLine)
                    {
                        addFold(Math.Max(0, fn.Span.StartLine - 1), Math.Max(0, fn.Span.EndLine - 1), null);
                    }
                    CollectTemplateFolds(fn.Body, addFold);
                    break;
                case WowSwitchNode swn:
                    if (!swn.Span.IsEmpty && swn.Span.EndLine > swn.Span.StartLine)
                    {
                        addFold(Math.Max(0, swn.Span.StartLine - 1), Math.Max(0, swn.Span.EndLine - 1), null);
                    }
                    for (var c = 0; c < swn.Cases.Count; c++) CollectTemplateFolds(swn.Cases[c].Body, addFold);
                    break;
            }
        }
    }

    private static bool TryExtractTokenUnderCursor(
        IncrementalTextBuffer buffer,
        LspPosition position,
        out string symbol,
        out bool isCssClass,
        out bool isLessVar,
        out LspRange range)
    {
        symbol = string.Empty;
        isCssClass = false;
        isLessVar = false;
        range = new LspRange(position, position);

        var lineText = buffer.GetLineText(position.Line);
        if (string.IsNullOrEmpty(lineText)) return false;

        var col = Math.Clamp(position.Character, 0, lineText.Length);
        var pos = col == lineText.Length && col > 0 ? col - 1 : col;
        if (!IsTokenChar(lineText[pos]) && pos > 0 && IsTokenChar(lineText[pos - 1]))
        {
            pos--;
        }
        if (!IsTokenChar(lineText[pos])) return false;

        var start = pos;
        while (start > 0 && IsTokenChar(lineText[start - 1])) start--;
        var end = pos + 1;
        while (end < lineText.Length && IsTokenChar(lineText[end])) end++;

        if (start > 0 && lineText[start - 1] == '@')
        {
            var candidate = lineText.Substring(start - 1, end - start + 1);
            if (!IsDirectiveWord(candidate))
            {
                isLessVar = true;
                symbol = candidate;
                range = new LspRange(new LspPosition(position.Line, start - 1), new LspPosition(position.Line, end));
                return true;
            }
            return false;
        }

        symbol = lineText.Substring(start, end - start);
        range = new LspRange(new LspPosition(position.Line, start), new LspPosition(position.Line, end));

        // Detect CSS class token: `.foo` in style, `class="foo bar"`, or `class:foo={...}`
        var beforeStart = lineText.Substring(0, start);
        if ((start > 0 && lineText[start - 1] == '.' && (start == 1 || !WorkspaceSymbolIndex.IsIdentPart(lineText[start - 2]))) ||
            beforeStart.EndsWith("class:", StringComparison.Ordinal) ||
            IsInsideClassQuote(beforeStart))
        {
            isCssClass = true;
            return true;
        }

        // Standard C# / template identifier must not contain `-`
        if (symbol.Contains('-')) return false;
        return CSharpCompletionEngine.IsValidIdentifier(symbol);
    }

    private static List<LspRange> FindOccurrencesInDocument(
        IncrementalTextBuffer buffer,
        IndexedWowDocument indexed,
        string symbol,
        bool isCssClass,
        bool isLessVar)
    {
        var results = new List<LspRange>();
        var text = buffer.Text;
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(symbol)) return results;

        var styleStart = !indexed.Ast.StyleSpan.IsEmpty
            ? indexed.Ast.StyleSpan.StartOffset
            : text.IndexOf("<style", StringComparison.OrdinalIgnoreCase);

        var pos = 0;
        while (pos < text.Length)
        {
            var idx = text.IndexOf(symbol, pos, StringComparison.Ordinal);
            if (idx < 0) break;
            var end = idx + symbol.Length;
            pos = end;

            var validBefore = idx == 0 || !IsTokenChar(text[idx - 1]);
            var validAfter = end >= text.Length || !IsTokenChar(text[end]);
            if (!validBefore || !validAfter) continue;

            if (isLessVar)
            {
                if (styleStart >= 0 && idx < styleStart) continue;
                results.Add(new LspRange(buffer.GetPosition(idx), buffer.GetPosition(end)));
                continue;
            }

            if (isCssClass)
            {
                var inStyle = styleStart >= 0 && idx >= styleStart;
                var prevChar = idx > 0 ? text[idx - 1] : '\0';
                if (inStyle)
                {
                    if (prevChar == '.')
                    {
                        results.Add(new LspRange(buffer.GetPosition(idx), buffer.GetPosition(end)));
                    }
                }
                else
                {
                    var pPos = buffer.GetPosition(idx);
                    var lineBefore = buffer.GetLineText(pPos.Line).Substring(0, Math.Min(pPos.Character, buffer.GetLineText(pPos.Line).Length));
                    if (lineBefore.EndsWith("class:", StringComparison.Ordinal) || IsInsideClassQuote(lineBefore))
                    {
                        results.Add(new LspRange(pPos, buffer.GetPosition(end)));
                    }
                }
                continue;
            }

            // Regular C# / component symbol: skip matches inside `<style>` except `{token.*}`
            if (styleStart >= 0 && idx >= styleStart) continue;

            // Don't match if preceded by `class:` or `.` (unless it's member access `this.symbol` / `obj.symbol`?)
            // Allow `.symbol` only if symbol is a member, skip string literals & comments
            if (IsInsideStringOrCommentOnLine(buffer, idx)) continue;

            results.Add(new LspRange(buffer.GetPosition(idx), buffer.GetPosition(end)));
        }

        return results;
    }

    private static bool IsInsideStringOrCommentOnLine(IncrementalTextBuffer buffer, int offset)
    {
        var pos = buffer.GetPosition(offset);
        var line = buffer.GetLineText(pos.Line);
        var limit = Math.Min(pos.Character, line.Length);
        var inQuote = '\0';
        for (var i = 0; i < limit; i++)
        {
            var c = line[i];
            if (inQuote != '\0')
            {
                if (c == '\\' && i + 1 < limit) { i++; continue; }
                if (c == inQuote) inQuote = '\0';
                continue;
            }
            if (c == '/' && i + 1 < limit && line[i + 1] == '/') return true;
            if (c == '"' || c == '\'') inQuote = c;
        }
        return inQuote != '\0';
    }

    private static bool IsInsideClassQuote(string lineBefore)
    {
        var idx = lineBefore.LastIndexOf("class=", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return false;
        var after = lineBefore.Substring(idx + 6).TrimStart();
        if (after.Length == 0 || (after[0] != '"' && after[0] != '\'')) return false;
        var q = after[0];
        return after.IndexOf(q, 1) < 0;
    }

    private static bool IsTokenChar(char c) => WorkspaceSymbolIndex.IsIdentPart(c) || c == '-';

    private static bool IsDirectiveWord(string s)
        => s is "@namespace" or "@using" or "@import" or "@component" or "@param" or "@inherits" or "@typeparam" or "@stylekey" or "@codebehind"
            or "@if" or "@else" or "@for" or "@switch" or "@case" or "@default";
}
