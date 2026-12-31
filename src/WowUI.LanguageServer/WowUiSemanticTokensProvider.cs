using WowUI.Compiler.Core;

namespace WowUI.LanguageServer;

/// <summary>
/// Zero-reflection, Native AOT-safe LSP 3.16+ semantic tokens provider for <c>.wowui</c> files.
/// Emits standard semantic token types across top-level directives, <c>&lt;script&gt;</c> C#,
/// <c>&lt;template&gt;</c> JSX/interpolations, and <c>&lt;style&gt;</c> CSS/LESS so both
/// Visual Studio 2022/2026 (<c>Microsoft.VisualStudio.LanguageServer.Client</c>) and VS Code
/// render Roslyn-grade C# and native CSS/LESS syntax highlighting alongside TextMate.
/// </summary>
public static class WowUiSemanticTokensProvider
{
    internal static readonly string[] TokenTypesArray =
    [
        "namespace",  // 0
        "type",       // 1
        "class",      // 2
        "struct",     // 3
        "interface",  // 4
        "enum",       // 5
        "parameter",  // 6
        "variable",   // 7
        "property",   // 8
        "method",     // 9
        "function",   // 10
        "keyword",    // 11
        "comment",    // 12
        "string",     // 13
        "number",     // 14
        "operator",   // 15
        "macro"       // 16
    ];

    internal static readonly string[] TokenModifiersArray =
    [
        "declaration", // bit 0 (1)
        "readonly",    // bit 1 (2)
        "static"       // bit 2 (4)
    ];

    public static IReadOnlyList<string> TokenTypes => TokenTypesArray;
    public static IReadOnlyList<string> TokenModifiers => TokenModifiersArray;

    private const int TokNamespace = 0;
    private const int TokType = 1;
    private const int TokClass = 2;
    private const int TokStruct = 3;
    private const int TokInterface = 4;
    private const int TokEnum = 5;
    private const int TokParameter = 6;
    private const int TokVariable = 7;
    private const int TokProperty = 8;
    private const int TokMethod = 9;
    private const int TokFunction = 10;
    private const int TokKeyword = 11;
    private const int TokComment = 12;
    private const int TokString = 13;
    private const int TokNumber = 14;
    private const int TokOperator = 15;
    private const int TokMacro = 16;

    private const int ModDeclaration = 1 << 0;

    private static readonly HashSet<string> CSharpKeywords =
    [
        with(StringComparer.Ordinal),
        "abstract", "add", "alias", "and", "as", "ascending", "async", "await", "base", "bool",
        "break", "by", "byte", "case", "catch", "char", "checked", "class", "const", "continue",
        "decimal", "default", "delegate", "descending", "do", "double", "dynamic", "else", "enum",
        "equals", "event", "explicit", "extern", "false", "field", "file", "finally", "fixed",
        "float", "for", "foreach", "from", "get", "global", "goto", "group", "if", "implicit",
        "in", "init", "int", "interface", "internal", "into", "is", "join", "let", "lock", "long",
        "managed", "nameof", "namespace", "new", "nint", "not", "nuint", "null", "object", "on",
        "operator", "or", "orderby", "out", "override", "params", "partial", "private", "protected",
        "public", "readonly", "record", "ref", "remove", "required", "return", "sbyte", "scoped",
        "sealed", "select", "set", "short", "sizeof", "stackalloc", "static", "string", "struct",
        "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked",
        "unmanaged", "unsafe", "ushort", "using", "var", "virtual", "void", "volatile", "when",
        "where", "while", "with", "yield"
    ];

    private static readonly HashSet<string> KnownStructs =
    [
        with(StringComparer.Ordinal),
        "ColorRgba", "NodeId", "EdgeInsets", "LayoutRect", "BoxShadow", "DateTime", "TimeSpan",
        "Guid", "CancellationToken", "KeyModifiers", "Vector2", "Matrix3x2", "Span", "ReadOnlySpan"
    ];

    private static readonly HashSet<string> KnownEnums =
    [
        with(StringComparer.Ordinal),
        "VirtualKey", "ElementTag", "ThemeAlgorithm", "DisplayMode", "FlexDirection",
        "JustifyContent", "AlignItems", "PositionType", "OverflowMode", "CursorKind",
        "DesktopKey", "TouchPhase", "EventPhase", "ElementStateFlags"
    ];

    private static readonly HashSet<string> KnownClasses =
    [
        with(StringComparer.Ordinal),
        "Signal", "IReadOnlySignal", "Computed", "ReactiveEffect", "ObservableObject", "RelayCommand", "AsyncRelayCommand",
        "RoutedEvent", "NodeArena", "ConfigProvider", "ThemeConfig", "SeedTokenPatch", "AliasToken",
        "MapToken", "SeedToken", "ButtonToken", "List", "Dictionary", "HashSet", "Queue", "Stack",
        "ObservableCollection", "Task", "ValueTask", "Action", "Func", "Predicate", "Console",
        "Math", "MathF", "String", "StringBuilder", "Enumerable", "Environment", "File", "Path",
        "Exception", "InvalidOperationException", "ArgumentException", "ArgumentNullException",
        "FastColor", "StyleResolver", "ReactiveScheduler", "WowComponent", "DeclarativeComponent",
        "AntComponentBase", "Ui", "UiAsyncRuntime"
    ];

    private static readonly HashSet<string> CssValueKeywords =
    [
        with(StringComparer.OrdinalIgnoreCase),
        "flex", "inline-flex", "grid", "inline-grid", "block", "inline", "inline-block", "none",
        "auto", "row", "row-reverse", "column", "column-reverse", "wrap", "nowrap", "wrap-reverse",
        "center", "start", "end", "flex-start", "flex-end", "space-between", "space-around",
        "space-evenly", "stretch", "baseline", "relative", "absolute", "fixed", "sticky", "static",
        "hidden", "visible", "scroll", "clip", "solid", "dashed", "dotted", "double", "transparent",
        "currentColor", "inherit", "initial", "unset", "bold", "bolder", "lighter", "normal",
        "italic", "oblique", "pointer", "default", "not-allowed", "ease", "ease-in", "ease-out",
        "ease-in-out", "linear", "infinite", "inset", "all", "important"
    ];

    private static readonly HashSet<string> CssFunctions =
    [
        with(StringComparer.OrdinalIgnoreCase),
        "lighten", "darken", "fade", "mix", "saturate", "desaturate", "spin", "calc", "min", "max",
        "clamp", "var", "env", "rgb", "rgba", "hsl", "hsla", "linear-gradient", "radial-gradient",
        "minmax", "repeat", "url", "cubic-bezier", "steps", "translate", "translateX", "translateY",
        "scale", "rotate", "blur"
    ];

    private readonly record struct RawToken(int Line, int Character, int Length, int TokenType, int Modifiers);

    private sealed class CSharpSymbolTable
    {
        public HashSet<string> Types { get; } = [with(StringComparer.Ordinal)];
        public HashSet<string> Properties { get; } = [with(StringComparer.Ordinal)];
        public HashSet<string> Fields { get; } = [with(StringComparer.Ordinal)];
        public HashSet<string> Methods { get; } = [with(StringComparer.Ordinal)];
        public HashSet<string> Parameters { get; } = [with(StringComparer.Ordinal)];
    }

    internal static LspSemanticTokensResult Compute(IncrementalTextBuffer buffer, IndexedWowDocument indexed)
        => Compute(buffer, indexed, workspace: null);

    internal static LspSemanticTokensResult Compute(IncrementalTextBuffer buffer, IndexedWowDocument indexed, WorkspaceSymbolIndex? workspace)
    {
        var source = buffer.Text;
        if (string.IsNullOrEmpty(source))
        {
            return new LspSemanticTokensResult([]);
        }

        var lineMap = buffer;
        var tokens = new List<RawToken>(256);
        var symbols = BuildCSharpSymbolTable(source, indexed, workspace);
        var ast = indexed.Ast;

        var scriptStart = ast.ScriptSpan.Length > 0 ? ast.ScriptSpan.StartOffset : -1;
        var scriptEnd = scriptStart >= 0 ? Math.Min(source.Length, scriptStart + ast.ScriptSpan.Length) : -1;
        var templateStart = ast.TemplateSpan.Length > 0 ? ast.TemplateSpan.StartOffset : -1;
        var templateEnd = templateStart >= 0 ? Math.Min(source.Length, templateStart + ast.TemplateSpan.Length) : -1;
        var styleStart = ast.StyleSpan.Length > 0 ? ast.StyleSpan.StartOffset : -1;
        var styleEnd = styleStart >= 0 ? Math.Min(source.Length, styleStart + ast.StyleSpan.Length) : -1;
        var headerStart = ast.ComponentHeaderSpan.Length > 0 ? ast.ComponentHeaderSpan.StartOffset : -1;
        var headerEnd = headerStart >= 0 ? Math.Min(source.Length, headerStart + ast.ComponentHeaderSpan.Length) : -1;
        var bodyStart = ast.ComponentBodySpan.Length > 0 ? ast.ComponentBodySpan.StartOffset : -1;
        var bodyEnd = bodyStart >= 0 ? Math.Min(source.Length, bodyStart + ast.ComponentBodySpan.Length) : -1;

        // 1. Top-level directives outside <script>/<template>/<style>/@component
        TokenizeTopLevelDirectives(source, lineMap, tokens, symbols, scriptStart, scriptEnd, templateStart, templateEnd, styleStart, styleEnd, headerStart, headerEnd, bodyStart, bodyEnd);

        // 1b. C+D @component header declaration (@component Name<T>(Type Param = default) where T : ...)
        if (ast.SyntaxKind == WowComponentSyntaxKind.ComponentDeclaration && headerStart >= 0 && headerEnd > headerStart)
        {
            TokenizeComponentDeclarationHeader(source, ast, lineMap, tokens, symbols);
        }

        // 1c. C+D top-level `return` keyword before `(...)`
        if (ast.SyntaxKind == WowComponentSyntaxKind.ComponentDeclaration &&
            !ast.ReturnSpan.IsEmpty &&
            ast.ReturnSpan.StartOffset + 6 <= source.Length &&
            source.AsSpan(ast.ReturnSpan.StartOffset, 6).SequenceEqual("return".AsSpan()))
        {
            AddSpanToken(lineMap, tokens, ast.ReturnSpan.StartOffset, 6, TokKeyword, 0);
        }

        // 2. <script>...</script> or @component member zone C#
        if (scriptStart >= 0 && scriptEnd > scriptStart)
        {
            TokenizeCSharpSlice(source, scriptStart, scriptEnd, lineMap, tokens, symbols);
        }

        // 3. <template>...</template> or @component return (...) template
        if (templateStart >= 0 && templateEnd > templateStart)
        {
            TokenizeTemplateSlice(source, templateStart, templateEnd, lineMap, tokens, symbols);
        }

        // 4. <style>...</style> CSS / LESS
        if (styleStart >= 0 && styleEnd > styleStart)
        {
            TokenizeStyleSlice(source, styleStart, styleEnd, lineMap, tokens, isLess: string.Equals(ast.StyleLang, "less", StringComparison.OrdinalIgnoreCase));
        }

        return EncodeTokens(tokens);
    }

    private static CSharpSymbolTable BuildCSharpSymbolTable(string source, IndexedWowDocument indexed, WorkspaceSymbolIndex? workspace)
    {
        var table = new CSharpSymbolTable();
        table.Parameters.Add("value");

        if (!string.IsNullOrWhiteSpace(indexed.ComponentName))
        {
            table.Types.Add(indexed.ComponentName);
        }

        for (var i = 0; i < indexed.Ast.TypeParams.Count; i++)
        {
            table.Types.Add(indexed.Ast.TypeParams[i].Name);
        }

        for (var i = 0; i < indexed.Params.Count; i++)
        {
            table.Properties.Add(indexed.Params[i].Name);
        }

        for (var i = 0; i < indexed.ScriptMembers.Count; i++)
        {
            var m = indexed.ScriptMembers[i];
            switch (m.Kind)
            {
                case ScriptMemberKind.Type:
                    table.Types.Add(m.Name);
                    break;
                case ScriptMemberKind.Property:
                    table.Properties.Add(m.Name);
                    break;
                case ScriptMemberKind.Field:
                    table.Fields.Add(m.Name);
                    break;
                case ScriptMemberKind.Method:
                    table.Methods.Add(m.Name);
                    break;
            }
        }

        if (workspace is not null)
        {
            var codeBehind = workspace.GetCodeBehindMembers(indexed);
            for (var i = 0; i < codeBehind.Count; i++)
            {
                var m = codeBehind[i];
                switch (m.Kind)
                {
                    case ScriptMemberKind.Type:
                        table.Types.Add(m.Name);
                        break;
                    case ScriptMemberKind.Property:
                        table.Properties.Add(m.Name);
                        break;
                    case ScriptMemberKind.Field:
                        table.Fields.Add(m.Name);
                        break;
                    case ScriptMemberKind.Method:
                        table.Methods.Add(m.Name);
                        break;
                }
            }
        }

        // Also scan nested class members & method parameters in <script> so inner ViewModels get full coloring.
        var scriptSpan = indexed.Ast.ScriptSpan;
        if (scriptSpan.Length > 0)
        {
            var start = scriptSpan.StartOffset;
            var end = Math.Min(source.Length, start + scriptSpan.Length);
            ScanNestedCSharpDeclarations(source, start, end, table);
        }

        return table;
    }

    private static void ScanNestedCSharpDeclarations(string source, int start, int end, CSharpSymbolTable table)
    {
        var i = start;
        while (i < end)
        {
            var c = source[i];
            if (c == '/' && i + 1 < end && source[i + 1] == '/')
            {
                i = SkipToLineEnd(source, i, end);
                continue;
            }
            if (c == '/' && i + 1 < end && source[i + 1] == '*')
            {
                i = SkipBlockComment(source, i + 2, end);
                continue;
            }
            if (c is '"' or '\'')
            {
                i = SkipSimpleQuoted(source, i, end, c);
                continue;
            }

            if (IsIdentStart(c))
            {
                var wStart = i;
                while (i < end && IsIdentPart(source[i])) i++;
                var word = source[wStart..i];

                if (word is "class" or "struct" or "record" or "interface" or "enum")
                {
                    var p = SkipWs(source, i, end);
                    if (p < end && IsIdentStart(source[p]))
                    {
                        var nStart = p;
                        while (p < end && IsIdentPart(source[p])) p++;
                        table.Types.Add(source[nStart..p]);
                    }
                }
                else if (word is "public" or "private" or "protected" or "internal")
                {
                    // Scan modifiers -> type -> memberName -> ( or { or ; or =
                    var p = SkipWs(source, i, end);
                    while (p < end && IsIdentStart(source[p]))
                    {
                        var mStart = p;
                        while (p < end && IsIdentPart(source[p])) p++;
                        var mod = source[mStart..p];
                        if (mod is "static" or "readonly" or "const" or "sealed" or "abstract" or "virtual" or "override" or "partial" or "async" or "new" or "required" or "unsafe")
                        {
                            p = SkipWs(source, p, end);
                            continue;
                        }
                        // mod is the return/member type (or constructor name)
                        p = SkipGenericAndArrayTypeSuffix(source, p, end);
                        p = SkipWs(source, p, end);
                        if (p < end && source[p] == '(')
                        {
                            // Constructor: capture parameters inside (...)
                            ScanParameterList(source, p + 1, end, table);
                            break;
                        }
                        if (p < end && IsIdentStart(source[p]))
                        {
                            var nameStart = p;
                            while (p < end && IsIdentPart(source[p])) p++;
                            var memberName = source[nameStart..p];
                            var after = SkipWs(source, p, end);
                            if (after < end && source[after] == '(')
                            {
                                table.Methods.Add(memberName);
                                ScanParameterList(source, after + 1, end, table);
                            }
                            else if (after < end && (source[after] == '{' || (source[after] == '=' && after + 1 < end && source[after + 1] == '>')))
                            {
                                table.Properties.Add(memberName);
                            }
                            else if (after < end && (source[after] == ';' || source[after] == '='))
                            {
                                table.Fields.Add(memberName);
                            }
                        }
                        break;
                    }
                }
                continue;
            }

            i++;
        }
    }

    private static void ScanParameterList(string source, int pos, int end, CSharpSymbolTable table)
    {
        var depth = 1;
        var p = pos;
        string? lastIdent = null;
        while (p < end && depth > 0)
        {
            var c = source[p];
            if (c == '(') { depth++; p++; continue; }
            if (c == ')')
            {
                depth--;
                if (depth == 0 && !string.IsNullOrEmpty(lastIdent) && !CSharpKeywords.Contains(lastIdent))
                {
                    table.Parameters.Add(lastIdent);
                }
                p++;
                continue;
            }
            if (c == ',' && depth == 1)
            {
                if (!string.IsNullOrEmpty(lastIdent) && !CSharpKeywords.Contains(lastIdent))
                {
                    table.Parameters.Add(lastIdent);
                }
                lastIdent = null;
                p++;
                continue;
            }
            if (c == '=' && depth == 1)
            {
                if (!string.IsNullOrEmpty(lastIdent) && !CSharpKeywords.Contains(lastIdent))
                {
                    table.Parameters.Add(lastIdent);
                }
                lastIdent = null;
                while (p < end && source[p] != ',' && source[p] != ')') p++;
                continue;
            }
            if (IsIdentStart(c))
            {
                var wStart = p;
                while (p < end && IsIdentPart(source[p])) p++;
                lastIdent = source[wStart..p];
                continue;
            }
            p++;
        }
    }

    private static void TokenizeTopLevelDirectives(
        string source,
        IncrementalTextBuffer lineMap,
        List<RawToken> tokens,
        CSharpSymbolTable symbols,
        int scriptStart, int scriptEnd,
        int templateStart, int templateEnd,
        int styleStart, int styleEnd,
        int headerStart, int headerEnd,
        int bodyStart, int bodyEnd)
    {
        var lineStart = 0;
        while (lineStart < source.Length)
        {
            var lineEnd = lineStart;
            while (lineEnd < source.Length && source[lineEnd] != '\r' && source[lineEnd] != '\n') lineEnd++;

            var insideSection =
                (scriptStart >= 0 && lineStart >= scriptStart && lineStart < scriptEnd) ||
                (templateStart >= 0 && lineStart >= templateStart && lineStart < templateEnd) ||
                (styleStart >= 0 && lineStart >= styleStart && lineStart < styleEnd) ||
                (headerStart >= 0 && lineStart >= headerStart && lineStart < headerEnd) ||
                (bodyStart >= 0 && lineStart >= bodyStart && lineStart < bodyEnd);

            if (!insideSection)
            {
                var p = SkipWsOnLine(source, lineStart, lineEnd);
                if (p < lineEnd && source[p] == '@')
                {
                    var kwStart = p;
                    p++;
                    while (p < lineEnd && IsIdentPart(source[p])) p++;
                    var directive = source[kwStart..p];
                    if (directive is "@namespace" or "@using" or "@import" or "@param" or "@inherits" or "@typeparam" or "@stylekey" or "@codebehind" or "@liveActivity" or "@inject" or "@viewmodel")
                    {
                        AddSpanToken(lineMap, tokens, kwStart, p - kwStart, TokKeyword, 0);
                        if (directive == "@namespace")
                        {
                            TokenizeNamespaceSegments(source, p, lineEnd, lineMap, tokens);
                        }
                        else if (directive == "@using")
                        {
                            TokenizeUsingDirectiveRemainder(source, p, lineEnd, lineMap, tokens);
                        }
                        else if (directive == "@import")
                        {
                            TokenizeImportDirectiveRemainder(source, p, lineEnd, lineMap, tokens, symbols);
                        }
                        else
                        {
                            TokenizeCSharpSlice(source, p, lineEnd, lineMap, tokens, symbols);
                        }
                    }
                }
            }

            lineStart = lineEnd;
            if (lineStart < source.Length && source[lineStart] == '\r') lineStart++;
            if (lineStart < source.Length && source[lineStart] == '\n') lineStart++;
        }
    }

    private static void TokenizeUsingDirectiveRemainder(
        string source,
        int start,
        int end,
        IncrementalTextBuffer lineMap,
        List<RawToken> tokens)
    {
        var eqIdx = source.IndexOf('=', start, Math.Max(0, end - start));
        if (eqIdx > start)
        {
            var aliasPos = SkipWsOnLine(source, start, eqIdx);
            var aliasEnd = aliasPos;
            while (aliasEnd < eqIdx && IsIdentPart(source[aliasEnd])) aliasEnd++;
            if (aliasEnd > aliasPos)
            {
                AddSpanToken(lineMap, tokens, aliasPos, aliasEnd - aliasPos, TokType, ModDeclaration);
            }
            AddSpanToken(lineMap, tokens, eqIdx, 1, TokOperator, 0);
            TokenizeQualifiedTypeSegments(source, eqIdx + 1, end, lineMap, tokens);
            return;
        }

        var p = SkipWsOnLine(source, start, end);
        if (p + 6 <= end && source.AsSpan(p, 6).SequenceEqual("static".AsSpan()) &&
            (p + 6 == end || char.IsWhiteSpace(source[p + 6])))
        {
            AddSpanToken(lineMap, tokens, p, 6, TokKeyword, 0);
            TokenizeQualifiedTypeSegments(source, p + 6, end, lineMap, tokens);
            return;
        }

        TokenizeNamespaceSegments(source, start, end, lineMap, tokens);
    }

    private static void TokenizeImportDirectiveRemainder(
        string source,
        int start,
        int end,
        IncrementalTextBuffer lineMap,
        List<RawToken> tokens,
        CSharpSymbolTable symbols)
    {
        var p = SkipWsOnLine(source, start, end);
        if (p >= end) return;

        // Check for alias before '=': `@import AdminCard = "./admin/WowCard.wowui";` or `@import Alias = Ns.Type`
        var eqIdx = source.IndexOf('=', p, end - p);
        var quoteIdx = source.IndexOf('"', p, end - p);
        if (eqIdx > p && (quoteIdx < 0 || eqIdx < quoteIdx))
        {
            var aliasEnd = p;
            while (aliasEnd < eqIdx && IsIdentPart(source[aliasEnd])) aliasEnd++;
            if (aliasEnd > p)
            {
                AddSpanToken(lineMap, tokens, p, aliasEnd - p, TokType, ModDeclaration);
            }
            AddSpanToken(lineMap, tokens, eqIdx, 1, TokOperator, 0);
            p = SkipWsOnLine(source, eqIdx + 1, end);
        }

        if (p < end && (source[p] == '"' || source[p] == '\''))
        {
            var sStart = p;
            var sEnd = SkipSimpleQuoted(source, p, end, source[p]);
            AddSpanToken(lineMap, tokens, sStart, sEnd - sStart, TokString, 0);
            return;
        }

        TokenizeCSharpSlice(source, p, end, lineMap, tokens, symbols);
    }

    private static void TokenizeQualifiedTypeSegments(
        string source,
        int start,
        int end,
        IncrementalTextBuffer lineMap,
        List<RawToken> tokens)
    {
        var parts = new List<(int Start, int Length)>(4);
        var p = start;
        while (p < end)
        {
            if (IsIdentStart(source[p]))
            {
                var wStart = p;
                while (p < end && IsIdentPart(source[p])) p++;
                parts.Add((wStart, p - wStart));
                continue;
            }
            p++;
        }

        for (var i = 0; i < parts.Count; i++)
        {
            var (segStart, segLen) = parts[i];
            var isLast = i == parts.Count - 1;
            var word = source.Substring(segStart, segLen);
            var kind = isLast ? ClassifyTypeName(word) : TokNamespace;
            AddSpanToken(lineMap, tokens, segStart, segLen, kind, 0);
        }
    }

    private static void TokenizeComponentDeclarationHeader(
        string source,
        WowUiDocument ast,
        IncrementalTextBuffer lineMap,
        List<RawToken> tokens,
        CSharpSymbolTable symbols)
    {
        var hStart = ast.ComponentHeaderSpan.StartOffset;
        var hEnd = Math.Min(source.Length, ast.ComponentHeaderSpan.EndOffset);
        if (hEnd <= hStart) return;

        // 1. `@component` keyword
        var p = SkipWs(source, hStart, hEnd);
        if (p < hEnd && source[p] == '@')
        {
            var kwStart = p;
            p++;
            while (p < hEnd && IsIdentPart(source[p])) p++;
            AddSpanToken(lineMap, tokens, kwStart, p - kwStart, TokKeyword, 0);
        }

        // 2. Component class name
        if (!ast.ComponentNameSpan.IsEmpty)
        {
            AddMultiLineToken(source, lineMap, tokens, ast.ComponentNameSpan.StartOffset, Math.Min(source.Length, ast.ComponentNameSpan.EndOffset), TokClass, ModDeclaration);
            p = Math.Max(p, Math.Min(hEnd, ast.ComponentNameSpan.EndOffset));
        }

        // 3. Optional generic type parameters `<T1, T2>`
        p = SkipWs(source, p, hEnd);
        if (p < hEnd && source[p] == '<')
        {
            var angleEnd = FindMatchingDelimiter(source, p + 1, hEnd, '<', '>');
            var gPos = p + 1;
            while (gPos < angleEnd)
            {
                if (IsIdentStart(source[gPos]))
                {
                    var tpStart = gPos;
                    while (gPos < angleEnd && IsIdentPart(source[gPos])) gPos++;
                    AddSpanToken(lineMap, tokens, tpStart, gPos - tpStart, TokType, ModDeclaration);
                    continue;
                }
                gPos++;
            }
            p = angleEnd < hEnd ? angleEnd + 1 : hEnd;
        }

        // 4. Parameter list `(Type Param = default, ...)`
        p = SkipWs(source, p, hEnd);
        if (p < hEnd && source[p] == '(')
        {
            var parenEnd = FindMatchingDelimiter(source, p + 1, hEnd, '(', ')');
            for (var i = 0; i < ast.Params.Count; i++)
            {
                var param = ast.Params[i];
                if (param.Span.StartOffset < p || param.Span.StartOffset > parenEnd) continue;

                if (!param.TypeSpan.IsEmpty)
                {
                    TokenizeCSharpSlice(source, param.TypeSpan.StartOffset, Math.Min(parenEnd, param.TypeSpan.EndOffset), lineMap, tokens, symbols);
                }
                if (!param.NameSpan.IsEmpty)
                {
                    AddMultiLineToken(source, lineMap, tokens, param.NameSpan.StartOffset, Math.Min(parenEnd, param.NameSpan.EndOffset), TokParameter, ModDeclaration);
                }
                if (!param.DefaultExpressionSpan.IsEmpty)
                {
                    TokenizeCSharpSlice(source, param.DefaultExpressionSpan.StartOffset, Math.Min(parenEnd, param.DefaultExpressionSpan.EndOffset), lineMap, tokens, symbols);
                }
            }
            p = parenEnd < hEnd ? parenEnd + 1 : hEnd;
        }

        // 5. Optional `where` constraints or `: BaseType` before `{`
        p = SkipWs(source, p, hEnd);
        if (p < hEnd)
        {
            TokenizeCSharpSlice(source, p, hEnd, lineMap, tokens, symbols);
        }
    }

    private static void TokenizeNamespaceSegments(string source, int start, int end, IncrementalTextBuffer lineMap, List<RawToken> tokens)
    {
        var p = start;
        while (p < end)
        {
            if (IsIdentStart(source[p]))
            {
                var wStart = p;
                while (p < end && IsIdentPart(source[p])) p++;
                AddSpanToken(lineMap, tokens, wStart, p - wStart, TokNamespace, 0);
                continue;
            }
            p++;
        }
    }

    private static void TokenizeCSharpSlice(
        string source,
        int start,
        int end,
        IncrementalTextBuffer lineMap,
        List<RawToken> tokens,
        CSharpSymbolTable symbols)
    {
        var i = start;
        var prevWord = string.Empty;
        var prevWasDot = false;

        while (i < end)
        {
            var c = source[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }

            // Line comment // or ///
            if (c == '/' && i + 1 < end && source[i + 1] == '/')
            {
                var cStart = i;
                i = SkipToLineEnd(source, i, end);
                AddSpanToken(lineMap, tokens, cStart, i - cStart, TokComment, 0);
                continue;
            }

            // Block comment /* ... */
            if (c == '/' && i + 1 < end && source[i + 1] == '*')
            {
                var cStart = i;
                i = SkipBlockComment(source, i + 2, end);
                AddMultiLineToken(source, lineMap, tokens, cStart, i, TokComment, 0);
                continue;
            }

            // Preprocessor directive (#if, #pragma, #region, etc.)
            if (c == '#' && IsAtLineStart(source, i))
            {
                var pStart = i;
                i++;
                while (i < end && (source[i] == ' ' || source[i] == '\t')) i++;
                while (i < end && IsIdentPart(source[i])) i++;
                AddSpanToken(lineMap, tokens, pStart, i - pStart, TokMacro, 0);
                prevWord = string.Empty;
                prevWasDot = false;
                continue;
            }

            // Raw string """...""" (including N-quote """"..."""" and interpolated $"""...""" / $$"""...""")
            if (TryMatchRawStringStart(source, i, end, out var rawEnd))
            {
                var sStart = i;
                i = rawEnd;
                AddMultiLineToken(source, lineMap, tokens, sStart, i, TokString, 0);
                prevWord = string.Empty;
                prevWasDot = false;
                continue;
            }

            // Interpolated / Verbatim strings: $@"...", @$"...", $"...", @"...", "..."
            if ((c == '$' && i + 1 < end && source[i + 1] == '"') ||
                (c == '$' && i + 2 < end && source[i + 1] == '@' && source[i + 2] == '"') ||
                (c == '@' && i + 2 < end && source[i + 1] == '$' && source[i + 2] == '"'))
            {
                var verbatim = source[i] == '@' || source[i + 1] == '@';
                var prefixLen = verbatim ? 3 : 2;
                i = TokenizeInterpolatedString(source, i, prefixLen, verbatim, end, lineMap, tokens, symbols);
                prevWord = string.Empty;
                prevWasDot = false;
                continue;
            }

            if (c == '@' && i + 1 < end && source[i + 1] == '"')
            {
                var sStart = i;
                i += 2;
                while (i < end)
                {
                    if (source[i] == '"')
                    {
                        if (i + 1 < end && source[i + 1] == '"') { i += 2; continue; }
                        i++;
                        break;
                    }
                    i++;
                }
                AddMultiLineToken(source, lineMap, tokens, sStart, i, TokString, 0);
                prevWord = string.Empty;
                prevWasDot = false;
                continue;
            }

            if (c == '"')
            {
                var sStart = i;
                i = SkipSimpleQuoted(source, i, end, '"');
                AddSpanToken(lineMap, tokens, sStart, i - sStart, TokString, 0);
                prevWord = string.Empty;
                prevWasDot = false;
                continue;
            }

            if (c == '\'')
            {
                var sStart = i;
                i = SkipSimpleQuoted(source, i, end, '\'');
                AddSpanToken(lineMap, tokens, sStart, i - sStart, TokString, 0);
                prevWord = string.Empty;
                prevWasDot = false;
                continue;
            }

            // Numeric literal
            if (char.IsAsciiDigit(c))
            {
                var nStart = i;
                if (c == '0' && i + 1 < end && (source[i + 1] == 'x' || source[i + 1] == 'X'))
                {
                    i += 2;
                    while (i < end && (char.IsAsciiHexDigit(source[i]) || source[i] == '_')) i++;
                }
                else if (c == '0' && i + 1 < end && (source[i + 1] == 'b' || source[i + 1] == 'B'))
                {
                    i += 2;
                    while (i < end && (source[i] == '0' || source[i] == '1' || source[i] == '_')) i++;
                }
                else
                {
                    while (i < end && (char.IsAsciiDigit(source[i]) || source[i] == '_')) i++;
                    if (i + 1 < end && source[i] == '.' && char.IsAsciiDigit(source[i + 1]))
                    {
                        i++;
                        while (i < end && (char.IsAsciiDigit(source[i]) || source[i] == '_')) i++;
                    }
                    if (i < end && (source[i] == 'e' || source[i] == 'E'))
                    {
                        i++;
                        if (i < end && (source[i] == '+' || source[i] == '-')) i++;
                        while (i < end && (char.IsAsciiDigit(source[i]) || source[i] == '_')) i++;
                    }
                }
                while (i < end && source[i] is 'f' or 'F' or 'd' or 'D' or 'm' or 'M' or 'u' or 'U' or 'l' or 'L') i++;
                AddSpanToken(lineMap, tokens, nStart, i - nStart, TokNumber, 0);
                prevWord = string.Empty;
                prevWasDot = false;
                continue;
            }

            // Identifiers & Keywords
            if (IsIdentStart(c))
            {
                var wStart = i;
                while (i < end && IsIdentPart(source[i])) i++;
                var word = source[wStart..i];
                var afterWs = SkipWs(source, i, end);
                var nextChar = afterWs < end ? source[afterWs] : '\0';

                if (CSharpKeywords.Contains(word))
                {
                    AddSpanToken(lineMap, tokens, wStart, word.Length, TokKeyword, 0);
                    prevWord = word;
                    prevWasDot = false;
                    continue;
                }

                var (tokType, mods) = ClassifyCSharpIdentifier(word, prevWord, prevWasDot, nextChar, source, afterWs, end, symbols);
                if (tokType >= 0)
                {
                    AddSpanToken(lineMap, tokens, wStart, word.Length, tokType, mods);
                }

                prevWord = word;
                prevWasDot = false;
                continue;
            }

            // Multi-char operators
            if (c == '=' && i + 1 < end && source[i + 1] == '>')
            {
                AddSpanToken(lineMap, tokens, i, 2, TokOperator, 0);
                i += 2;
                prevWord = string.Empty;
                prevWasDot = false;
                continue;
            }

            if (c == '.')
            {
                prevWasDot = true;
                i++;
                continue;
            }

            if (c is '=' or '+' or '-' or '*' or '/' or '%' or '!' or '<' or '>' or '&' or '|' or '^' or '?' or '~')
            {
                var opStart = i;
                i++;
                if (i < end && source[i] is '=' or '+' or '-' or '&' or '|' or '?' or '<' or '>') i++;
                AddSpanToken(lineMap, tokens, opStart, i - opStart, TokOperator, 0);
                prevWord = string.Empty;
                prevWasDot = false;
                continue;
            }

            if (c is '{' or '}' or '(' or ')' or '[' or ']' or ';' or ',' or ':')
            {
                if (c != ':') prevWord = string.Empty;
                prevWasDot = false;
            }

            i++;
        }
    }

    private static (int TokenType, int Modifiers) ClassifyCSharpIdentifier(
        string word,
        string prevWord,
        bool prevWasDot,
        char nextChar,
        string source,
        int afterWs,
        int end,
        CSharpSymbolTable symbols)
    {
        if (prevWord is "class" or "record")
            return (TokClass, ModDeclaration);
        if (prevWord == "struct")
            return (TokStruct, ModDeclaration);
        if (prevWord == "interface")
            return (TokInterface, ModDeclaration);
        if (prevWord == "enum")
            return (TokEnum, ModDeclaration);
        if (prevWord == "new")
            return (ClassifyTypeName(word), 0);

        if (nextChar == '(' || (nextChar == '<' && LooksLikeGenericCall(source, afterWs, end)))
        {
            if (symbols.Types.Contains(word))
            {
                // Constructor declaration/call
                return (TokClass, 0);
            }
            return (TokMethod, 0);
        }

        if (prevWasDot)
        {
            if (symbols.Methods.Contains(word)) return (TokMethod, 0);
            if (symbols.Properties.Contains(word) || char.IsUpper(word[0])) return (TokProperty, 0);
            return (TokVariable, 0);
        }

        if (symbols.Parameters.Contains(word))
            return (TokParameter, 0);
        if (symbols.Fields.Contains(word))
            return (TokVariable, 0);
        if (symbols.Properties.Contains(word))
            return (TokProperty, 0);
        if (symbols.Methods.Contains(word))
            return (TokMethod, 0);
        if (symbols.Types.Contains(word) || KnownClasses.Contains(word) || KnownStructs.Contains(word) || KnownEnums.Contains(word))
            return (ClassifyTypeName(word), 0);

        // Generic type reference or type before identifier (e.g. `CustomType foo` or `Foo<T>`)
        if (char.IsUpper(word[0]) && (nextChar == '<' || (afterWs > 0 && afterWs < end && IsIdentStart(source[afterWs]))))
            return (ClassifyTypeName(word), 0);

        // Cast `(MyType)`
        if (char.IsUpper(word[0]) && nextChar == ')')
            return (ClassifyTypeName(word), 0);

        if (word.StartsWith('_'))
            return (TokVariable, 0);

        if (char.IsUpper(word[0]) && nextChar == '.')
            return (ClassifyTypeName(word), 0);

        return (TokVariable, 0);
    }

    private static int ClassifyTypeName(string word)
    {
        if (KnownStructs.Contains(word)) return TokStruct;
        if (KnownEnums.Contains(word)) return TokEnum;
        if (word.Length >= 2 && word[0] == 'I' && char.IsUpper(word[1])) return TokInterface;
        return TokClass;
    }

    private static bool LooksLikeGenericCall(string source, int ltPos, int end)
    {
        var depth = 0;
        var p = ltPos;
        while (p < end)
        {
            var c = source[p];
            if (c == '<') depth++;
            else if (c == '>')
            {
                depth--;
                if (depth == 0)
                {
                    var next = SkipWs(source, p + 1, end);
                    return next < end && source[next] == '(';
                }
            }
            else if (c is ';' or '{' or '}' or '\r' or '\n')
            {
                return false;
            }
            p++;
        }
        return false;
    }

    private static int TokenizeInterpolatedString(
        string source,
        int start,
        int prefixLen,
        bool verbatim,
        int end,
        IncrementalTextBuffer lineMap,
        List<RawToken> tokens,
        CSharpSymbolTable symbols)
    {
        var segStart = start;
        var i = start + prefixLen;

        while (i < end)
        {
            var c = source[i];
            if (c == '"')
            {
                if (verbatim && i + 1 < end && source[i + 1] == '"')
                {
                    i += 2;
                    continue;
                }
                i++;
                AddMultiLineToken(source, lineMap, tokens, segStart, i, TokString, 0);
                return i;
            }
            if (!verbatim && c == '\\' && i + 1 < end)
            {
                i += 2;
                continue;
            }
            if (c == '{')
            {
                if (i + 1 < end && source[i + 1] == '{')
                {
                    i += 2;
                    continue;
                }
                // Flush preceding string segment including '{'
                if (i > segStart)
                {
                    AddMultiLineToken(source, lineMap, tokens, segStart, i, TokString, 0);
                }

                var exprStart = i + 1;
                var depth = 1;
                var p = exprStart;
                while (p < end && depth > 0)
                {
                    if (source[p] is '"' or '\'')
                    {
                        p = SkipSimpleQuoted(source, p, end, source[p]);
                        continue;
                    }
                    if (source[p] == '{') depth++;
                    else if (source[p] == '}') depth--;
                    if (depth > 0) p++;
                }

                if (p > exprStart)
                {
                    TokenizeCSharpSlice(source, exprStart, p, lineMap, tokens, symbols);
                }

                i = p < end ? p + 1 : end;
                segStart = i;
                continue;
            }
            if (c == '}' && i + 1 < end && source[i + 1] == '}')
            {
                i += 2;
                continue;
            }
            if (!verbatim && (c == '\r' || c == '\n'))
            {
                AddMultiLineToken(source, lineMap, tokens, segStart, i, TokString, 0);
                return i;
            }
            i++;
        }

        if (i > segStart)
        {
            AddMultiLineToken(source, lineMap, tokens, segStart, i, TokString, 0);
        }
        return i;
    }

    private static void TokenizeTemplateSlice(
        string source,
        int start,
        int end,
        IncrementalTextBuffer lineMap,
        List<RawToken> tokens,
        CSharpSymbolTable symbols)
    {
        var i = start;
        while (i < end)
        {
            var c = source[i];
            if (c == '<' && i + 3 < end && source[i + 1] == '!' && source[i + 2] == '-' && source[i + 3] == '-')
            {
                var cStart = i;
                i += 4;
                while (i + 2 < end && !(source[i] == '-' && source[i + 1] == '-' && source[i + 2] == '>')) i++;
                if (i + 2 < end) i += 3; else i = end;
                AddMultiLineToken(source, lineMap, tokens, cStart, i, TokComment, 0);
                continue;
            }

            if (c == '@' && i + 1 < end && IsIdentStart(source[i + 1]))
            {
                var dStart = i;
                i++;
                while (i < end && IsIdentPart(source[i])) i++;
                var dir = source[dStart..i];
                if (dir is "@if" or "@else" or "@for" or "@switch" or "@case" or "@default")
                {
                    AddSpanToken(lineMap, tokens, dStart, dir.Length, TokKeyword, 0);
                    var p = SkipWs(source, i, end);
                    if (p < end && source[p] == '(')
                    {
                        var exprStart = p + 1;
                        var exprEnd = FindMatchingDelimiter(source, exprStart, end, '(', ')');
                        TokenizeCSharpSlice(source, exprStart, exprEnd, lineMap, tokens, symbols);
                        i = exprEnd < end ? exprEnd + 1 : end;
                    }
                }
                continue;
            }

            if (c == '<')
            {
                var p = i + 1;
                if (p < end && source[p] == '/') p++;
                if (p < end && IsIdentStart(source[p]))
                {
                    var tStart = p;
                    while (p < end && (IsIdentPart(source[p]) || source[p] == '-' || source[p] == '.')) p++;
                    var tagName = source[tStart..p];
                    var isComponent = char.IsUpper(tagName[0]) || tagName.Contains('.');
                    AddSpanToken(lineMap, tokens, tStart, tagName.Length, isComponent ? TokClass : TokKeyword, 0);

                    // Scan attributes until '>'
                    i = TokenizeTemplateTagAttributes(source, p, end, lineMap, tokens, symbols);
                    continue;
                }
            }

            if (c == '{')
            {
                var exprStart = i + 1;
                var exprEnd = FindMatchingDelimiter(source, exprStart, end, '{', '}');
                if (exprEnd > exprStart)
                {
                    TokenizeCSharpSlice(source, exprStart, exprEnd, lineMap, tokens, symbols);
                }
                i = exprEnd < end ? exprEnd + 1 : end;
                continue;
            }

            i++;
        }
    }

    private static int TokenizeTemplateTagAttributes(
        string source,
        int start,
        int end,
        IncrementalTextBuffer lineMap,
        List<RawToken> tokens,
        CSharpSymbolTable symbols)
    {
        var i = start;
        while (i < end)
        {
            var c = source[i];
            if (c == '>') return i + 1;
            if (c == '/' && i + 1 < end && source[i + 1] == '>') return i + 2;
            if (char.IsWhiteSpace(c)) { i++; continue; }

            if (c is '"' or '\'')
            {
                var sStart = i;
                i = SkipSimpleQuoted(source, i, end, c);
                AddSpanToken(lineMap, tokens, sStart, i - sStart, TokString, 0);
                continue;
            }

            if (c == '{')
            {
                var exprStart = i + 1;
                var exprEnd = FindMatchingDelimiter(source, exprStart, end, '{', '}');
                if (exprEnd > exprStart)
                {
                    TokenizeCSharpSlice(source, exprStart, exprEnd, lineMap, tokens, symbols);
                }
                i = exprEnd < end ? exprEnd + 1 : end;
                continue;
            }

            if (IsIdentStart(c))
            {
                var aStart = i;
                while (i < end && (IsIdentPart(source[i]) || source[i] == '-' || source[i] == ':')) i++;
                var attr = source[aStart..i];
                var colonIdx = attr.IndexOf(':');
                if (colonIdx > 0)
                {
                    AddSpanToken(lineMap, tokens, aStart, colonIdx, TokKeyword, 0);
                    if (colonIdx + 1 < attr.Length)
                    {
                        AddSpanToken(lineMap, tokens, aStart + colonIdx + 1, attr.Length - colonIdx - 1, TokProperty, 0);
                    }
                }
                else if (attr.StartsWith("on", StringComparison.Ordinal) && attr.Length > 2 && char.IsUpper(attr[2]))
                {
                    AddSpanToken(lineMap, tokens, aStart, attr.Length, TokMethod, 0);
                }
                else if (attr is "ref" or "command" or "commandParameter" or "slot")
                {
                    AddSpanToken(lineMap, tokens, aStart, attr.Length, TokKeyword, 0);
                }
                else
                {
                    AddSpanToken(lineMap, tokens, aStart, attr.Length, TokProperty, 0);
                }
                continue;
            }

            i++;
        }
        return i;
    }

    private static void TokenizeStyleSlice(
        string source,
        int start,
        int end,
        IncrementalTextBuffer lineMap,
        List<RawToken> tokens,
        bool isLess)
    {
        var i = start;
        var braceDepth = 0;

        while (i < end)
        {
            var c = source[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }

            // Block comment /* ... */
            if (c == '/' && i + 1 < end && source[i + 1] == '*')
            {
                var cStart = i;
                i = SkipBlockComment(source, i + 2, end);
                AddMultiLineToken(source, lineMap, tokens, cStart, i, TokComment, 0);
                continue;
            }

            // LESS line comment // (avoiding :// in URLs)
            if (isLess && c == '/' && i + 1 < end && source[i + 1] == '/' && (i == start || source[i - 1] != ':'))
            {
                var cStart = i;
                i = SkipToLineEnd(source, i, end);
                AddSpanToken(lineMap, tokens, cStart, i - cStart, TokComment, 0);
                continue;
            }

            if (c == '{')
            {
                // WowUI {token.*} interpolation inside values or top-level
                if (LooksLikeTokenInterpolation(source, i, end))
                {
                    i = TokenizeStyleTokenInterpolation(source, i, end, lineMap, tokens);
                    continue;
                }
                braceDepth++;
                i++;
                continue;
            }

            if (c == '}')
            {
                if (braceDepth > 0) braceDepth--;
                i++;
                continue;
            }

            // LESS variable declaration or at-rule (@var: val; or @keyframes)
            if (c == '@')
            {
                if (i + 1 < end && source[i + 1] == '{')
                {
                    var vStart = i + 2;
                    var vEnd = vStart;
                    while (vEnd < end && (IsIdentPart(source[vEnd]) || source[vEnd] == '-')) vEnd++;
                    if (vEnd > vStart)
                    {
                        AddSpanToken(lineMap, tokens, vStart, vEnd - vStart, TokVariable, 0);
                    }
                    i = vEnd < end && source[vEnd] == '}' ? vEnd + 1 : vEnd;
                    continue;
                }

                var atStart = i;
                i++;
                while (i < end && (IsIdentPart(source[i]) || source[i] == '-')) i++;
                var name = source[atStart..i];
                if (name is "@keyframes" or "@media" or "@supports" or "@import" or "@font-face" or "@layer")
                {
                    AddSpanToken(lineMap, tokens, atStart, name.Length, TokMacro, 0);
                    continue;
                }

                AddSpanToken(lineMap, tokens, atStart, name.Length, TokVariable, 0);
                var afterAt = SkipWs(source, i, end);
                if (afterAt < end && source[afterAt] == ':')
                {
                    i = TokenizeCssValueUntilTerminator(source, afterAt + 1, end, lineMap, tokens, isLess);
                }
                continue;
            }

            // Class selector / LESS mixin definition or call (.foo, .pill-box(...), .@{prefix}-card)
            if (c == '.')
            {
                var sStart = i;
                i++;
                if (i < end && source[i] == '@' && i + 1 < end && source[i + 1] == '{')
                {
                    // .@{var}-suffix
                    var varStart = i + 2;
                    var varEnd = varStart;
                    while (varEnd < end && (IsIdentPart(source[varEnd]) || source[varEnd] == '-')) varEnd++;
                    if (varEnd > varStart) AddSpanToken(lineMap, tokens, varStart, varEnd - varStart, TokVariable, 0);
                    i = varEnd < end && source[varEnd] == '}' ? varEnd + 1 : varEnd;
                    var tailStart = i;
                    while (i < end && (IsIdentPart(source[i]) || source[i] == '-')) i++;
                    if (i > tailStart) AddSpanToken(lineMap, tokens, tailStart, i - tailStart, TokClass, 0);
                    continue;
                }
                while (i < end && (IsIdentPart(source[i]) || source[i] == '-')) i++;
                var afterDot = SkipWs(source, i, end);
                if (afterDot < end && source[afterDot] == '(')
                {
                    // Mixin definition or call
                    AddSpanToken(lineMap, tokens, sStart, i - sStart, TokFunction, 0);
                    var argsEnd = FindMatchingDelimiter(source, afterDot + 1, end, '(', ')');
                    _ = TokenizeCssValueUntilTerminator(source, afterDot + 1, argsEnd, lineMap, tokens, isLess);
                    i = argsEnd < end ? argsEnd + 1 : end;
                    continue;
                }
                AddSpanToken(lineMap, tokens, sStart, i - sStart, TokClass, 0);
                continue;
            }

            // ID selector (#app)
            if (c == '#')
            {
                var sStart = i;
                i++;
                while (i < end && (IsIdentPart(source[i]) || source[i] == '-')) i++;
                AddSpanToken(lineMap, tokens, sStart, i - sStart, TokClass, 0);
                continue;
            }

            // Parent selector & / &-primary
            if (c == '&')
            {
                var sStart = i;
                i++;
                while (i < end && (IsIdentPart(source[i]) || source[i] == '-')) i++;
                AddSpanToken(lineMap, tokens, sStart, i - sStart, TokClass, 0);
                continue;
            }

            // Pseudo-class / pseudo-element (:hover, ::before)
            if (c == ':')
            {
                var pStart = i;
                i++;
                if (i < end && source[i] == ':') i++;
                while (i < end && (IsIdentPart(source[i]) || source[i] == '-')) i++;
                if (i > pStart + 1)
                {
                    AddSpanToken(lineMap, tokens, pStart, i - pStart, TokClass, 0);
                }
                continue;
            }

            // CSS property declaration vs tag selector
            if (IsIdentStart(c) || (c == '-' && i + 1 < end && source[i + 1] == '-'))
            {
                var wStart = i;
                while (i < end && (IsIdentPart(source[i]) || source[i] == '-')) i++;
                var afterW = SkipWs(source, i, end);
                if (braceDepth > 0 && afterW < end && source[afterW] == ':' && !LooksLikePseudoSelectorLine(source, afterW, end))
                {
                    AddSpanToken(lineMap, tokens, wStart, i - wStart, TokProperty, 0);
                    i = TokenizeCssValueUntilTerminator(source, afterW + 1, end, lineMap, tokens, isLess);
                    continue;
                }

                // Tag selector (div, button, from, to, etc.)
                AddSpanToken(lineMap, tokens, wStart, i - wStart, TokClass, 0);
                continue;
            }

            i++;
        }
    }

    private static bool LooksLikePseudoSelectorLine(string source, int colonPos, int end)
    {
        var p = colonPos + 1;
        if (p < end && source[p] == ':') return true;
        // If there is whitespace after ':', it's a property declaration (e.g. `color: red;`).
        if (p < end && char.IsWhiteSpace(source[p])) return false;
        while (p < end && source[p] != '\r' && source[p] != '\n' && source[p] != ';' && source[p] != '{' && source[p] != '}') p++;
        return p < end && source[p] == '{';
    }

    private static int TokenizeCssValueUntilTerminator(
        string source,
        int start,
        int end,
        IncrementalTextBuffer lineMap,
        List<RawToken> tokens,
        bool isLess)
    {
        var i = start;
        while (i < end)
        {
            var c = source[i];
            if (c == ';') return i + 1;
            if (c == '}') return i;
            if (char.IsWhiteSpace(c)) { i++; continue; }

            if (c == '/' && i + 1 < end && source[i + 1] == '*')
            {
                var cStart = i;
                i = SkipBlockComment(source, i + 2, end);
                AddMultiLineToken(source, lineMap, tokens, cStart, i, TokComment, 0);
                continue;
            }
            if (isLess && c == '/' && i + 1 < end && source[i + 1] == '/' && (i == start || source[i - 1] != ':'))
            {
                var cStart = i;
                i = SkipToLineEnd(source, i, end);
                AddSpanToken(lineMap, tokens, cStart, i - cStart, TokComment, 0);
                continue;
            }

            if (c == '{' && LooksLikeTokenInterpolation(source, i, end))
            {
                i = TokenizeStyleTokenInterpolation(source, i, end, lineMap, tokens);
                continue;
            }

            if (c == '@')
            {
                var vStart = i;
                i++;
                while (i < end && (IsIdentPart(source[i]) || source[i] == '-')) i++;
                AddSpanToken(lineMap, tokens, vStart, i - vStart, TokVariable, 0);
                continue;
            }

            if (c == '#')
            {
                var hexStart = i;
                i++;
                while (i < end && char.IsAsciiHexDigit(source[i])) i++;
                AddSpanToken(lineMap, tokens, hexStart, i - hexStart, TokString, 0);
                continue;
            }

            if (c is '"' or '\'')
            {
                var sStart = i;
                i = SkipSimpleQuoted(source, i, end, c);
                AddSpanToken(lineMap, tokens, sStart, i - sStart, TokString, 0);
                continue;
            }

            if (char.IsAsciiDigit(c) || (c == '-' && i + 1 < end && char.IsAsciiDigit(source[i + 1])))
            {
                var nStart = i;
                if (c == '-') i++;
                while (i < end && (char.IsAsciiDigit(source[i]) || source[i] == '.')) i++;
                while (i < end && (char.IsAsciiLetter(source[i]) || source[i] == '%')) i++;
                AddSpanToken(lineMap, tokens, nStart, i - nStart, TokNumber, 0);
                continue;
            }

            if (IsIdentStart(c))
            {
                var wStart = i;
                while (i < end && (IsIdentPart(source[i]) || source[i] == '-')) i++;
                var word = source[wStart..i];
                var afterW = SkipWs(source, i, end);
                if (afterW < end && source[afterW] == '(')
                {
                    AddSpanToken(lineMap, tokens, wStart, word.Length, TokFunction, 0);
                }
                else if (CssFunctions.Contains(word))
                {
                    AddSpanToken(lineMap, tokens, wStart, word.Length, TokFunction, 0);
                }
                else if (CssValueKeywords.Contains(word))
                {
                    AddSpanToken(lineMap, tokens, wStart, word.Length, TokKeyword, 0);
                }
                else
                {
                    AddSpanToken(lineMap, tokens, wStart, word.Length, TokString, 0);
                }
                continue;
            }

            if (c is '+' or '-' or '*' or '/')
            {
                AddSpanToken(lineMap, tokens, i, 1, TokOperator, 0);
            }

            i++;
        }
        return i;
    }

    private static bool LooksLikeTokenInterpolation(string source, int bracePos, int end)
    {
        var p = SkipWs(source, bracePos + 1, end);
        return p + 5 <= end &&
               source.AsSpan(p, 5).SequenceEqual("token".AsSpan()) &&
               (p + 5 == end || !IsIdentPart(source[p + 5]));
    }

    private static int TokenizeStyleTokenInterpolation(
        string source,
        int bracePos,
        int end,
        IncrementalTextBuffer lineMap,
        List<RawToken> tokens)
    {
        var p = SkipWs(source, bracePos + 1, end);
        if (p + 5 <= end && source.AsSpan(p, 5).SequenceEqual("token".AsSpan()))
        {
            AddSpanToken(lineMap, tokens, p, 5, TokVariable, 0);
            p += 5;
        }

        while (p < end && source[p] != '}')
        {
            if (source[p] == '.')
            {
                p++;
                var propStart = p;
                while (p < end && IsIdentPart(source[p])) p++;
                if (p > propStart)
                {
                    AddSpanToken(lineMap, tokens, propStart, p - propStart, TokProperty, 0);
                }
                continue;
            }
            p++;
        }
        return p < end ? p + 1 : end;
    }

    private static LspSemanticTokensResult EncodeTokens(List<RawToken> rawTokens)
    {
        if (rawTokens.Count == 0)
        {
            return new LspSemanticTokensResult([]);
        }

        rawTokens.Sort(static (a, b) =>
        {
            var cmp = a.Line.CompareTo(b.Line);
            if (cmp != 0) return cmp;
            cmp = a.Character.CompareTo(b.Character);
            return cmp != 0 ? cmp : b.Length.CompareTo(a.Length);
        });

        var data = new List<int>(rawTokens.Count * 5);
        var prevLine = 0;
        var prevChar = 0;
        var lastLine = -1;
        var lastEndChar = -1;

        for (var i = 0; i < rawTokens.Count; i++)
        {
            var t = rawTokens[i];
            if (t.Length <= 0 || t.Line < 0 || t.Character < 0) continue;
            if (t.Line == lastLine && t.Character < lastEndChar) continue; // skip overlap

            var deltaLine = t.Line - prevLine;
            var deltaStart = deltaLine == 0 ? t.Character - prevChar : t.Character;
            data.Add(deltaLine);
            data.Add(deltaStart);
            data.Add(t.Length);
            data.Add(t.TokenType);
            data.Add(t.Modifiers);

            prevLine = t.Line;
            prevChar = t.Character;
            lastLine = t.Line;
            lastEndChar = t.Character + t.Length;
        }

        return new LspSemanticTokensResult(data.ToArray());
    }

    private static void AddSpanToken(IncrementalTextBuffer lineMap, List<RawToken> tokens, int offset, int length, int tokenType, int modifiers)
    {
        if (length <= 0) return;
        var pos = lineMap.GetPosition(offset);
        tokens.Add(new RawToken(pos.Line, pos.Character, length, tokenType, modifiers));
    }

    private static void AddMultiLineToken(string source, IncrementalTextBuffer lineMap, List<RawToken> tokens, int startOffset, int endOffset, int tokenType, int modifiers)
    {
        var pos = startOffset;
        while (pos < endOffset)
        {
            var lineEnd = pos;
            while (lineEnd < endOffset && source[lineEnd] != '\r' && source[lineEnd] != '\n') lineEnd++;
            if (lineEnd > pos)
            {
                AddSpanToken(lineMap, tokens, pos, lineEnd - pos, tokenType, modifiers);
            }
            pos = lineEnd;
            if (pos < endOffset && source[pos] == '\r') pos++;
            if (pos < endOffset && source[pos] == '\n') pos++;
        }
    }

    private static bool IsAtLineStart(string source, int offset)
    {
        var p = offset - 1;
        while (p >= 0 && (source[p] == ' ' || source[p] == '\t')) p--;
        return p < 0 || source[p] == '\n' || source[p] == '\r';
    }

    private static int SkipWs(string s, int p, int end)
    {
        while (p < end && char.IsWhiteSpace(s[p])) p++;
        return p;
    }

    private static int SkipWsOnLine(string s, int p, int end)
    {
        while (p < end && (s[p] == ' ' || s[p] == '\t')) p++;
        return p;
    }

    private static int SkipToLineEnd(string s, int p, int end)
    {
        while (p < end && s[p] != '\r' && s[p] != '\n') p++;
        return p;
    }

    private static int SkipBlockComment(string s, int p, int end)
    {
        while (p + 1 < end)
        {
            if (s[p] == '*' && s[p + 1] == '/') return p + 2;
            p++;
        }
        return end;
    }

    private static int SkipSimpleQuoted(string s, int start, int end, char quote)
    {
        var p = start + 1;
        while (p < end)
        {
            if (s[p] == '\\' && p + 1 < end) { p += 2; continue; }
            if (s[p] == quote) return p + 1;
            if (s[p] is '\r' or '\n') return p;
            p++;
        }
        return end;
    }

    private static int SkipGenericAndArrayTypeSuffix(string s, int p, int end)
    {
        while (p < end)
        {
            if (s[p] == '<')
            {
                var depth = 1;
                p++;
                while (p < end && depth > 0)
                {
                    if (s[p] == '<') depth++;
                    else if (s[p] == '>') depth--;
                    p++;
                }
                continue;
            }
            if (s[p] is '?' or '[' or ']' or '.' or ',')
            {
                p++;
                continue;
            }
            break;
        }
        return p;
    }

    private static bool TryMatchRawStringStart(string source, int start, int end, out int rawEnd)
    {
        rawEnd = start;
        var scan = start;
        while (scan < end && source[scan] == '$') scan++;
        var qStart = scan;
        while (scan < end && source[scan] == '"') scan++;
        var quoteCount = scan - qStart;
        if (quoteCount < 3)
        {
            return false;
        }

        var cursor = start;
        if (WowUiLexer.TrySkipCSharpStringLiteral(source, ref cursor, end) && cursor > start)
        {
            rawEnd = cursor;
            return true;
        }
        return false;
    }

    private static int FindMatchingDelimiter(string s, int start, int end, char open, char close)
    {
        var depth = 1;
        var p = start;
        while (p < end && depth > 0)
        {
            if (s[p] is '"' or '@' or '$' && WowUiLexer.TrySkipCSharpStringLiteral(s, ref p, end))
            {
                continue;
            }
            if (s[p] == '\'')
            {
                WowUiLexer.SkipCSharpCharLiteral(s, ref p, end);
                continue;
            }
            if (s[p] == open) depth++;
            else if (s[p] == close)
            {
                depth--;
                if (depth == 0) return p;
            }
            p++;
        }
        return end;
    }

    private static bool IsIdentStart(char c) => char.IsAsciiLetter(c) || c == '_';
    private static bool IsIdentPart(char c) => char.IsAsciiLetterOrDigit(c) || c == '_';
}
