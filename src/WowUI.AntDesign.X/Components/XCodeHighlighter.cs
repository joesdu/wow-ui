using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.X;

/// <summary>Lexical token classification emitted by <see cref="XCodeLexer"/>.</summary>
public enum XCodeTokenKind : byte
{
    /// <summary>Plain identifier, whitespace, or unstyled text.</summary>
    Plain = 0,
    /// <summary>Language reserved keyword.</summary>
    Keyword = 1,
    /// <summary>Type or class identifier.</summary>
    Type = 2,
    /// <summary>Quoted string or template literal.</summary>
    StringLiteral = 3,
    /// <summary>Single-line or block comment.</summary>
    Comment = 4,
    /// <summary>Numeric literal.</summary>
    Number = 5,
    /// <summary>Operator or punctuation symbol.</summary>
    Punctuation = 6,
    /// <summary>JSON key or CSS property identifier.</summary>
    Property = 7
}

/// <summary>Single styled lexical token span inside an <see cref="XCodeLine"/>.</summary>
public readonly record struct XCodeToken(XCodeTokenKind Kind, string Text);

/// <summary>Single tokenized source line emitted by <see cref="XCodeLexer.Tokenize"/>.</summary>
public readonly record struct XCodeLine(int LineNumber, IReadOnlyList<XCodeToken> Tokens);

/// <summary>
/// Zero-reflection, regex-free lexical syntax tokenizer supporting <c>csharp</c>, <c>typescript</c>,
/// <c>javascript</c>, <c>json</c>, <c>css</c>, <c>sql</c>, and <c>bash</c>.
/// </summary>
public static class XCodeLexer
{
    private static readonly HashSet<string> CSharpKeywords =
    [
        with(StringComparer.Ordinal),
        "abstract", "as", "async", "await", "base", "bool", "break", "byte", "case", "catch",
        "char", "checked", "class", "const", "continue", "decimal", "default", "delegate", "do",
        "double", "else", "enum", "event", "explicit", "extern", "false", "finally", "fixed",
        "float", "for", "foreach", "goto", "if", "implicit", "in", "init", "int", "interface",
        "internal", "is", "lock", "long", "namespace", "new", "nint", "nuint", "null", "object",
        "operator", "out", "override", "params", "partial", "private", "protected", "public",
        "readonly", "record", "ref", "required", "return", "sbyte", "scoped", "sealed", "short",
        "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true",
        "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "var",
        "virtual", "void", "volatile", "when", "where", "while", "with", "yield"
    ];

    private static readonly HashSet<string> JsTsKeywords =
    [
        with(StringComparer.Ordinal),
        "abstract", "any", "as", "async", "await", "bigint", "boolean", "break", "case", "catch",
        "class", "const", "continue", "debugger", "declare", "default", "delete", "do", "else",
        "enum", "export", "extends", "false", "finally", "for", "from", "function", "get", "if",
        "implements", "import", "in", "infer", "instanceof", "interface", "is", "keyof", "let",
        "module", "namespace", "never", "new", "null", "number", "object", "of", "override",
        "package", "private", "protected", "public", "readonly", "return", "satisfies", "set",
        "static", "string", "super", "switch", "symbol", "this", "throw", "true", "try", "type",
        "typeof", "undefined", "unique", "unknown", "var", "void", "while", "with", "yield"
    ];

    private static readonly HashSet<string> SqlKeywords =
    [
        with(StringComparer.OrdinalIgnoreCase),
        "SELECT", "FROM", "WHERE", "INSERT", "INTO", "VALUES", "UPDATE", "SET", "DELETE",
        "CREATE", "TABLE", "INDEX", "VIEW", "DROP", "ALTER", "ADD", "JOIN", "INNER", "LEFT",
        "RIGHT", "FULL", "OUTER", "ON", "AS", "AND", "OR", "NOT", "IN", "IS", "NULL", "TRUE",
        "FALSE", "ORDER", "BY", "GROUP", "HAVING", "LIMIT", "OFFSET", "DISTINCT", "UNION",
        "ALL", "CASE", "WHEN", "THEN", "ELSE", "END", "PRIMARY", "KEY", "FOREIGN", "REFERENCES",
        "ASC", "DESC", "COUNT", "SUM", "AVG", "MIN", "MAX", "EXISTS", "BETWEEN", "LIKE"
    ];

    private static readonly HashSet<string> BashKeywords =
    [
        with(StringComparer.Ordinal),
        "if", "then", "else", "elif", "fi", "for", "in", "do", "done", "while", "until",
        "case", "esac", "function", "return", "local", "export", "readonly", "declare",
        "unset", "shift", "break", "continue", "exit", "true", "false", "echo", "cd", "pwd",
        "set", "source", "eval", "exec", "trap"
    ];

    private static readonly HashSet<string> JsonKeywords =
    [
with(StringComparer.Ordinal),         "true", "false", "null"
    ];

    private static readonly HashSet<string> CssKeywords =
    [
        with(StringComparer.OrdinalIgnoreCase),
        "important", "inherit", "initial", "unset", "none", "auto", "flex", "grid", "block",
        "inline", "row", "column", "center", "transparent", "solid", "dashed", "hidden", "scroll",
        "absolute", "relative", "fixed", "sticky", "wrap", "nowrap"
    ];

    private enum LanguageKind : byte
    {
        Plain = 0,
        CSharp = 1,
        TypeScript = 2,
        JavaScript = 3,
        Json = 4,
        Css = 5,
        Sql = 6,
        Bash = 7
    }

    /// <summary>Tokenizes <paramref name="code"/> for <paramref name="language"/> into per-line styled token runs.</summary>
    public static IReadOnlyList<XCodeLine> Tokenize(string? code, string? language)
    {
        if (string.IsNullOrEmpty(code))
        {
            return [];
        }

        var lang = ResolveLanguage(language);
        var rawLines = SplitLines(code);
        var result = new XCodeLine[rawLines.Count];
        var inBlockComment = false;

        for (var i = 0; i < rawLines.Count; i++)
        {
            var tokens = TokenizeLine(rawLines[i], lang, ref inBlockComment);
            result[i] = new XCodeLine(i + 1, tokens);
        }

        return result;
    }

    private static LanguageKind ResolveLanguage(string? language)
    {
        if (string.IsNullOrWhiteSpace(language))
        {
            return LanguageKind.Plain;
        }

        return language.Trim().ToLowerInvariant() switch
        {
            "cs" or "c#" or "csharp" => LanguageKind.CSharp,
            "ts" or "tsx" or "typescript" => LanguageKind.TypeScript,
            "js" or "jsx" or "mjs" or "javascript" => LanguageKind.JavaScript,
            "json" or "jsonc" => LanguageKind.Json,
            "css" or "less" or "scss" => LanguageKind.Css,
            "sql" or "tsql" or "pgsql" => LanguageKind.Sql,
            "bash" or "sh" or "shell" or "zsh" => LanguageKind.Bash,
            _ => LanguageKind.Plain
        };
    }

    private static List<string> SplitLines(string text)
    {
        var lines = new List<string>(16);
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is '\r' or '\n')
            {
                lines.Add(text[start..i]);
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }
                start = i + 1;
            }
        }
        lines.Add(text[start..]);
        return lines;
    }

    private static List<XCodeToken> TokenizeLine(string line, LanguageKind lang, ref bool inBlockComment)
    {
        var tokens = new List<XCodeToken>(8);
        var len = line.Length;
        var pos = 0;

        while (pos < len)
        {
            if (inBlockComment)
            {
                var closeIdx = line.IndexOf("*/", pos, StringComparison.Ordinal);
                if (closeIdx < 0)
                {
                    tokens.Add(new XCodeToken(XCodeTokenKind.Comment, line[pos..]));
                    pos = len;
                }
                else
                {
                    tokens.Add(new XCodeToken(XCodeTokenKind.Comment, line[pos..(closeIdx + 2)]));
                    pos = closeIdx + 2;
                    inBlockComment = false;
                }
                continue;
            }

            var ch = line[pos];

            // Whitespace run
            if (ch is ' ' or '\t')
            {
                var wsStart = pos;
                while (pos < len && (line[pos] == ' ' || line[pos] == '\t'))
                {
                    pos++;
                }
                tokens.Add(new XCodeToken(XCodeTokenKind.Plain, line[wsStart..pos]));
                continue;
            }

            // Line comments: // (C#/TS/JS/CSS/JSONC), -- (SQL), # (Bash)
            if ((ch == '/' && pos + 1 < len && line[pos + 1] == '/' && lang is LanguageKind.CSharp or LanguageKind.TypeScript or LanguageKind.JavaScript or LanguageKind.Css or LanguageKind.Json)
                || (ch == '-' && pos + 1 < len && line[pos + 1] == '-' && lang == LanguageKind.Sql)
                || (ch == '#' && lang == LanguageKind.Bash))
            {
                tokens.Add(new XCodeToken(XCodeTokenKind.Comment, line[pos..]));
                pos = len;
                continue;
            }

            // Block comment /* ... */
            if (ch == '/' && pos + 1 < len && line[pos + 1] == '*'
                && lang is LanguageKind.CSharp or LanguageKind.TypeScript or LanguageKind.JavaScript or LanguageKind.Css or LanguageKind.Sql)
            {
                var closeIdx = line.IndexOf("*/", pos + 2, StringComparison.Ordinal);
                if (closeIdx < 0)
                {
                    tokens.Add(new XCodeToken(XCodeTokenKind.Comment, line[pos..]));
                    inBlockComment = true;
                    pos = len;
                }
                else
                {
                    tokens.Add(new XCodeToken(XCodeTokenKind.Comment, line[pos..(closeIdx + 2)]));
                    pos = closeIdx + 2;
                }
                continue;
            }

            // String literals
            if (ch == '"' || ch == '\'' || (ch == '`' && lang is LanguageKind.TypeScript or LanguageKind.JavaScript or LanguageKind.Bash))
            {
                var strStart = pos;
                pos++;
                while (pos < len)
                {
                    var cur = line[pos];
                    if (cur == '\\' && pos + 1 < len && lang != LanguageKind.Sql)
                    {
                        pos += 2;
                        continue;
                    }
                    if (cur == ch)
                    {
                        pos++;
                        break;
                    }
                    pos++;
                }

                var strText = line[strStart..pos];
                var kind = XCodeTokenKind.StringLiteral;
                if (lang == LanguageKind.Json && ch == '"')
                {
                    var look = pos;
                    while (look < len && (line[look] == ' ' || line[look] == '\t'))
                    {
                        look++;
                    }
                    if (look < len && line[look] == ':')
                    {
                        kind = XCodeTokenKind.Property;
                    }
                }
                tokens.Add(new XCodeToken(kind, strText));
                continue;
            }

            // Numbers (including hex 0x..., CSS units like 16px)
            if (IsAsciiDigit(ch) || (ch == '-' && pos + 1 < len && IsAsciiDigit(line[pos + 1]) && lang is LanguageKind.Json or LanguageKind.Css))
            {
                var numStart = pos;
                if (ch == '-')
                {
                    pos++;
                }
                if (pos + 1 < len && line[pos] == '0' && (line[pos + 1] == 'x' || line[pos + 1] == 'X'))
                {
                    pos += 2;
                    while (pos < len && IsHexDigit(line[pos]))
                    {
                        pos++;
                    }
                }
                else
                {
                    while (pos < len && (IsAsciiDigit(line[pos]) || line[pos] == '_'))
                    {
                        pos++;
                    }
                    if (pos < len && line[pos] == '.' && pos + 1 < len && IsAsciiDigit(line[pos + 1]))
                    {
                        pos++;
                        while (pos < len && (IsAsciiDigit(line[pos]) || line[pos] == '_'))
                        {
                            pos++;
                        }
                    }
                    if (pos < len && (line[pos] == 'e' || line[pos] == 'E'))
                    {
                        var exp = pos + 1;
                        if (exp < len && (line[exp] == '+' || line[exp] == '-'))
                        {
                            exp++;
                        }
                        if (exp < len && IsAsciiDigit(line[exp]))
                        {
                            pos = exp;
                            while (pos < len && IsAsciiDigit(line[pos]))
                            {
                                pos++;
                            }
                        }
                    }
                    if (lang == LanguageKind.Css)
                    {
                        while (pos < len && (IsAsciiLetter(line[pos]) || line[pos] == '%'))
                        {
                            pos++;
                        }
                    }
                    else if (lang == LanguageKind.CSharp && pos < len && line[pos] is 'f' or 'F' or 'd' or 'D' or 'm' or 'M' or 'u' or 'U' or 'l' or 'L')
                    {
                        pos++;
                    }
                }
                tokens.Add(new XCodeToken(XCodeTokenKind.Number, line[numStart..pos]));
                continue;
            }

            // CSS hex color (#1677FF)
            if (ch == '#' && lang == LanguageKind.Css && pos + 1 < len && IsHexDigit(line[pos + 1]))
            {
                var hexStart = pos;
                pos++;
                while (pos < len && IsHexDigit(line[pos]))
                {
                    pos++;
                }
                tokens.Add(new XCodeToken(XCodeTokenKind.Number, line[hexStart..pos]));
                continue;
            }

            // Bash variable ($VAR / ${VAR})
            if (ch == '$' && lang == LanguageKind.Bash)
            {
                var varStart = pos;
                pos++;
                if (pos < len && line[pos] == '{')
                {
                    var endBrace = line.IndexOf('}', pos + 1);
                    pos = endBrace >= 0 ? endBrace + 1 : len;
                }
                else
                {
                    while (pos < len && (IsIdentPart(line[pos]) || line[pos] is '?' or '@' or '*' or '#'))
                    {
                        pos++;
                    }
                }
                tokens.Add(new XCodeToken(XCodeTokenKind.Property, line[varStart..pos]));
                continue;
            }

            // Identifiers / keywords / CSS properties
            if (IsIdentStart(ch) || (lang == LanguageKind.Css && (ch == '-' || ch == '@' || ch == '.')))
            {
                var idStart = pos;
                pos++;
                while (pos < len && (IsIdentPart(line[pos]) || (lang is LanguageKind.Css or LanguageKind.Bash && line[pos] == '-')))
                {
                    pos++;
                }

                var ident = line[idStart..pos];
                var kind = ClassifyIdentifier(ident, line, pos, lang);
                tokens.Add(new XCodeToken(kind, ident));
                continue;
            }

            // Punctuation / operators
            tokens.Add(new XCodeToken(XCodeTokenKind.Punctuation, line[pos..(pos + 1)]));
            pos++;
        }

        return tokens;
    }

    private static XCodeTokenKind ClassifyIdentifier(string ident, string line, int nextPos, LanguageKind lang)
    {
        switch (lang)
        {
            case LanguageKind.CSharp:
                if (CSharpKeywords.Contains(ident))
                {
                    return XCodeTokenKind.Keyword;
                }
                if (ident.Length >= 2 && char.IsUpper(ident[0]) && HasLowerChar(ident))
                {
                    return XCodeTokenKind.Type;
                }
                return XCodeTokenKind.Plain;

            case LanguageKind.TypeScript:
            case LanguageKind.JavaScript:
                if (JsTsKeywords.Contains(ident))
                {
                    return XCodeTokenKind.Keyword;
                }
                if (ident.Length >= 2 && char.IsUpper(ident[0]) && HasLowerChar(ident))
                {
                    return XCodeTokenKind.Type;
                }
                return XCodeTokenKind.Plain;

            case LanguageKind.Json:
                return JsonKeywords.Contains(ident) ? XCodeTokenKind.Keyword : XCodeTokenKind.Plain;

            case LanguageKind.Sql:
                return SqlKeywords.Contains(ident) ? XCodeTokenKind.Keyword : XCodeTokenKind.Plain;

            case LanguageKind.Bash:
                return BashKeywords.Contains(ident) ? XCodeTokenKind.Keyword : XCodeTokenKind.Plain;

            case LanguageKind.Css:
                if (ident.StartsWith('@'))
                {
                    return XCodeTokenKind.Keyword;
                }
                if (ident.StartsWith('.'))
                {
                    return XCodeTokenKind.Type;
                }
                var look = nextPos;
                while (look < line.Length && (line[look] == ' ' || line[look] == '\t'))
                {
                    look++;
                }
                if (look < line.Length && line[look] == ':')
                {
                    return XCodeTokenKind.Property;
                }
                return CssKeywords.Contains(ident) ? XCodeTokenKind.Keyword : XCodeTokenKind.Plain;

            default:
                return XCodeTokenKind.Plain;
        }
    }

    private static bool HasLowerChar(string s)
    {
        for (var i = 1; i < s.Length; i++)
        {
            if (char.IsLower(s[i]))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsAsciiDigit(char c) => c is >= '0' and <= '9';
    private static bool IsAsciiLetter(char c) => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z');
    private static bool IsHexDigit(char c) => IsAsciiDigit(c) || c is (>= 'a' and <= 'f') or (>= 'A' and <= 'F');
    private static bool IsIdentStart(char c) => IsAsciiLetter(c) || c == '_' || c == '$';
    private static bool IsIdentPart(char c) => IsIdentStart(c) || IsAsciiDigit(c);
}

/// <summary>
/// Pure C# <see cref="DeclarativeComponent"/> zero-reflection syntax highlighter mirroring Ant Design X's
/// <c>CodeHighlighter</c>, rendering language badge, optional copy button, optional line numbers, and
/// themed lexical token runs for C#, TypeScript, JavaScript, JSON, CSS, SQL, and Bash.
/// </summary>
public sealed class XCodeHighlighter : XDeclarativeComponentBase
{
    private static readonly ComponentStyleKey CodeStyleKey = ComponentStyleKey.Register("XCodeHighlighter");
    private static readonly ushort ClassRoot = CssAtomRegistry.Intern("x-code-highlighter");
    private static readonly ushort ClassHeader = CssAtomRegistry.Intern("x-code-header");
    private static readonly ushort ClassLang = CssAtomRegistry.Intern("x-code-lang");
    private static readonly ushort ClassCopyBtn = CssAtomRegistry.Intern("x-code-copy-btn");
    private static readonly ushort ClassBody = CssAtomRegistry.Intern("x-code-body");
    private static readonly ushort ClassLine = CssAtomRegistry.Intern("x-code-line");
    private static readonly ushort ClassLineNum = CssAtomRegistry.Intern("x-code-line-num");
    private static readonly ushort ClassLineTokens = CssAtomRegistry.Intern("x-code-line-tokens");
    private static readonly ushort ClassTokPlain = CssAtomRegistry.Intern("x-code-tok-plain");
    private static readonly ushort ClassTokKeyword = CssAtomRegistry.Intern("x-code-tok-keyword");
    private static readonly ushort ClassTokType = CssAtomRegistry.Intern("x-code-tok-type");
    private static readonly ushort ClassTokString = CssAtomRegistry.Intern("x-code-tok-string");
    private static readonly ushort ClassTokComment = CssAtomRegistry.Intern("x-code-tok-comment");
    private static readonly ushort ClassTokNumber = CssAtomRegistry.Intern("x-code-tok-number");
    private static readonly ushort ClassTokPunctuation = CssAtomRegistry.Intern("x-code-tok-punctuation");
    private static readonly ushort ClassTokProperty = CssAtomRegistry.Intern("x-code-tok-property");

    private readonly Signal<string> _code;
    private readonly Signal<string> _language;
    private readonly Signal<bool> _showLineNumbers;
    private readonly Signal<bool> _showCopyButton;
    private readonly Signal<bool> _copied;
    private readonly NodeRef _copyButtonRef = new();

    /// <summary>Creates a new <see cref="XCodeHighlighter"/> component.</summary>
    public XCodeHighlighter(ReactiveScheduler? scheduler = null)
    {
        var sched = scheduler ?? ReactiveScheduler.Current;
        _code = new Signal<string>(string.Empty, sched);
        _language = new Signal<string>("csharp", sched);
        _showLineNumbers = new Signal<bool>(true, sched);
        _showCopyButton = new Signal<bool>(true, sched);
        _copied = new Signal<bool>(false, sched);
    }

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => CodeStyleKey;

    /// <summary>Source code text to tokenize and display.</summary>
    public string Code
    {
        get => _code.Value;
        set
        {
            _code.Value = value ?? string.Empty;
            _copied.Value = false;
        }
    }

    /// <summary>Language identifier (<c>csharp</c>, <c>typescript</c>, <c>javascript</c>, <c>json</c>, <c>css</c>, <c>sql</c>, <c>bash</c>).</summary>
    public string Language
    {
        get => _language.Value;
        set => _language.Value = string.IsNullOrWhiteSpace(value) ? "text" : value.Trim();
    }

    /// <summary>Whether to render 1-based line numbers beside each line (default <see langword="true"/>).</summary>
    public bool ShowLineNumbers
    {
        get => _showLineNumbers.Value;
        set => _showLineNumbers.Value = value;
    }

    /// <summary>Whether to render the Copy button in the header toolbar (default <see langword="true"/>).</summary>
    public bool ShowCopyButton
    {
        get => _showCopyButton.Value;
        set => _showCopyButton.Value = value;
    }

    /// <summary>True immediately after <see cref="CopyCode"/> has been invoked.</summary>
    public bool IsCopied => _copied.Value;

    /// <summary>Optional explicit <see cref="IClipboard"/> (falls back to ambient OS clipboard when hosted).</summary>
    public IClipboard? Clipboard { get; set; }

    /// <summary>Callback invoked with the raw <see cref="Code"/> string when the Copy button is clicked.</summary>
    public Action<string>? OnCopy { get; set; }

    /// <summary>Mounted Copy button node, or <see cref="NodeId.None"/>.</summary>
    public NodeId CopyButtonNode => _copyButtonRef.Current;

    /// <summary>Current tokenized lines produced by <see cref="XCodeLexer.Tokenize"/>.</summary>
    public IReadOnlyList<XCodeLine> TokenizedLines => XCodeLexer.Tokenize(_code.Value, _language.Value);

    /// <summary>Copies the current <see cref="Code"/> to the active clipboard, triggers <see cref="OnCopy"/>, and marks <see cref="IsCopied"/> true.</summary>
    public void CopyCode()
    {
        var raw = _code.Peek();
        _ = (Clipboard ?? InputServicesAmbient.TryGetClipboard(MountedArena))?.SetText(raw);
        _copied.Value = true;
        OnCopy?.Invoke(raw);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var root = Ui.Div("x-code-highlighter", b =>
        {
            b.Div("x-code-header", hdr =>
            {
                hdr.Text(() => _language.Value.ToLowerInvariant()).Class("x-code-lang");
                hdr.If(
                    () => _showCopyButton.Value,
                    () => Ui.Button(() => _copied.Value ? AmbientLocale.CopiedText : AmbientLocale.CopyText)
                        .Class("x-code-copy-btn")
                        .Data("action", "copy-code")
                        .TabIndex(0)
                        .Ref(_copyButtonRef)
                        .OnClick(CopyCode));
            });

            b.Div("x-code-body", body =>
            {
                body.Dynamic(linesBuilder =>
                {
                    var lines = XCodeLexer.Tokenize(_code.Value, _language.Value);
                    var showNums = _showLineNumbers.Value;

                    for (var i = 0; i < lines.Count; i++)
                    {
                        var line = lines[i];
                        linesBuilder.Div("x-code-line", row =>
                        {
                            if (showNums)
                            {
                                row.Text(line.LineNumber.ToString(CultureInfo.InvariantCulture))
                                    .Class("x-code-line-num");
                            }

                            row.Div("x-code-line-tokens", runs =>
                            {
                                for (var t = 0; t < line.Tokens.Count; t++)
                                {
                                    var tok = line.Tokens[t];
                                    runs.Text(tok.Text)
                                        .Class(TokenClassName(tok.Kind))
                                        .Data("token-kind", tok.Kind.ToString().ToLowerInvariant());
                                }
                            });
                        }).Data("line", line.LineNumber.ToString(CultureInfo.InvariantCulture));
                    }
                });
            });
        })
        .Data("language", () => _language.Value);

        return BindRoot(root);
    }

    /// <inheritdoc />
    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var lang = _language.Value;
        var code = _code.Value;
        var copied = _copied.Value;
        var lineCount = string.IsNullOrEmpty(code) ? 0 : XCodeLexer.Tokenize(code, lang).Count;

        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: string.IsNullOrWhiteSpace(lang) ? "Code" : $"Code ({lang})",
            value: lineCount.ToString(CultureInfo.InvariantCulture),
            helpText: copied ? AmbientLocale.CopiedText : null);
    }

    /// <inheritdoc />
    protected override void BuildXStyles(StyleSheetBuilder css, in XThemeToken token)
    {
        var t = token;
        css.Rule(ClassRoot)
            .FlexColumn()
            .BorderRadius(t.Alias.BorderRadiusLG)
            .Border(1f, t.BubbleBorderColor)
            .Background(t.CodeBlockBg);

        css.Rule(ClassHeader)
            .FlexRow()
            .AlignCenter()
            .Padding(6f, 12f)
            .Border(1f, t.Alias.ColorSplit)
            .Background(t.SourceChipBg);

        css.Rule(ClassLang)
            .FlexGrow(1f)
            .FontSize(t.Alias.FontSizeSM)
            .FontWeight(600)
            .Color(t.Alias.ColorTextSecondary);

        css.Rule(ClassCopyBtn)
            .Padding(2f, 8f)
            .BorderRadius(4f)
            .Border(1f, t.BubbleBorderColor)
            .Background(t.Alias.ColorBgContainer)
            .Color(t.Alias.ColorText)
            .FontSize(t.Alias.FontSizeSM);

        css.Rule(ClassBody)
            .FlexColumn()
            .Gap(2f)
            .Padding(10f, 12f);

        css.Rule(ClassLine)
            .FlexRow()
            .AlignCenter()
            .Gap(8f);

        css.Rule(ClassLineNum)
            .Width(28f)
            .FontSize(t.Alias.FontSizeSM)
            .Color(t.CodeCommentColor);

        css.Rule(ClassLineTokens)
            .FlexRow()
            .FlexGrow(1f);

        css.Rule(ClassTokPlain)
            .FontSize(t.Alias.FontSizeSM)
            .Color(t.Alias.ColorText);

        css.Rule(ClassTokKeyword)
            .FontSize(t.Alias.FontSizeSM)
            .FontWeight(600)
            .Color(t.CodeKeywordColor);

        css.Rule(ClassTokType)
            .FontSize(t.Alias.FontSizeSM)
            .Color(t.Alias.ColorPrimary);

        css.Rule(ClassTokString)
            .FontSize(t.Alias.FontSizeSM)
            .Color(t.CodeStringColor);

        css.Rule(ClassTokComment)
            .FontSize(t.Alias.FontSizeSM)
            .Color(t.CodeCommentColor);

        css.Rule(ClassTokNumber)
            .FontSize(t.Alias.FontSizeSM)
            .Color(t.CodeNumberColor);

        css.Rule(ClassTokPunctuation)
            .FontSize(t.Alias.FontSizeSM)
            .Color(t.Alias.ColorTextSecondary);

        css.Rule(ClassTokProperty)
            .FontSize(t.Alias.FontSizeSM)
            .Color(t.Alias.ColorInfo);
    }

    private static string TokenClassName(XCodeTokenKind kind) => kind switch
    {
        XCodeTokenKind.Keyword => "x-code-tok-keyword",
        XCodeTokenKind.Type => "x-code-tok-type",
        XCodeTokenKind.StringLiteral => "x-code-tok-string",
        XCodeTokenKind.Comment => "x-code-tok-comment",
        XCodeTokenKind.Number => "x-code-tok-number",
        XCodeTokenKind.Punctuation => "x-code-tok-punctuation",
        XCodeTokenKind.Property => "x-code-tok-property",
        _ => "x-code-tok-plain"
    };
}
