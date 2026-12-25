using System.Collections.Frozen;

namespace WowUI.ArcDesign;

/// <summary>Supported syntax languages for <see cref="ArcSyntaxHighlighter"/>.</summary>
public enum ArcSyntaxLanguage : byte
{
    PlainText = 0,
    CSharp = 1,
    Json = 2,
    Xml = 3,
    Css = 4,
    JavaScript = 5,
    TypeScript = 6,
    Python = 7,
    Sql = 8,
    Markdown = 9
}

/// <summary>Semantic syntax token classification produced by <see cref="ArcSyntaxHighlighter"/>.</summary>
public enum ArcSyntaxTokenKind : byte
{
    Plain = 0,
    Keyword = 1,
    Type = 2,
    StringLiteral = 3,
    Number = 4,
    Comment = 5,
    Operator = 6,
    Punctuation = 7,
    Property = 8,
    Tag = 9
}

/// <summary>Single contiguous syntax-highlighted token span within a source line.</summary>
public readonly record struct ArcSyntaxSpan(
    int Start,
    int Length,
    ArcSyntaxTokenKind Kind,
    string Text);

/// <summary>
/// Zero-reflection, Monarch-style pure C# line tokenizer powering <see cref="ArcCodeEditor"/>
/// and <see cref="ArcDiffEditor"/> across 10 programming and markup languages.
/// </summary>
public static class ArcSyntaxHighlighter
{
    private static readonly FrozenSet<string> CSharpKeywords = new[]
    {
        "abstract", "and", "as", "async", "await", "base", "bool", "break", "byte", "case", "catch",
        "char", "checked", "class", "const", "continue", "decimal", "default", "delegate", "do",
        "double", "else", "enum", "event", "explicit", "extern", "false", "finally", "fixed",
        "float", "for", "foreach", "get", "goto", "if", "implicit", "in", "init", "int", "interface",
        "internal", "is", "lock", "long", "namespace", "new", "not", "null", "object", "operator",
        "or", "out", "override", "params", "partial", "private", "protected", "public", "readonly",
        "record", "ref", "required", "return", "sbyte", "sealed", "set", "short", "sizeof",
        "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true", "try",
        "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "var", "virtual",
        "void", "volatile", "when", "where", "while", "with", "yield"
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> CSharpTypes = new[]
    {
        "Action", "Boolean", "Byte", "Char", "ColorRgba", "Console", "DateTime", "Decimal",
        "Dictionary", "Double", "Exception", "Func", "Guid", "HashSet", "IReadOnlyList", "Int16",
        "Int32", "Int64", "List", "Math", "MathF", "NodeArena", "NodeId", "Object", "ReadOnlySpan",
        "Single", "Span", "String", "StringBuilder", "Task", "TimeSpan", "ValueTask"
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> JavaScriptKeywords = new[]
    {
        "async", "await", "break", "case", "catch", "class", "const", "continue", "debugger",
        "default", "delete", "do", "else", "export", "extends", "false", "finally", "for", "from",
        "function", "if", "import", "in", "instanceof", "let", "new", "null", "of", "return",
        "static", "super", "switch", "this", "throw", "true", "try", "typeof", "undefined", "var",
        "void", "while", "with", "yield"
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> TypeScriptKeywords = new[]
    {
        "abstract", "as", "async", "await", "break", "case", "catch", "class", "const", "continue",
        "debugger", "declare", "default", "delete", "do", "else", "enum", "export", "extends",
        "false", "finally", "for", "from", "function", "if", "implements", "import", "in", "infer",
        "instanceof", "interface", "is", "keyof", "let", "namespace", "new", "null", "of",
        "override", "private", "protected", "public", "readonly", "return", "satisfies", "static",
        "super", "switch", "this", "throw", "true", "try", "type", "typeof", "undefined", "var",
        "void", "while", "with", "yield"
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> TypeScriptTypes = new[]
    {
        "Array", "Date", "Map", "Partial", "Promise", "Readonly", "Record", "Required", "Set",
        "any", "bigint", "boolean", "never", "number", "object", "string", "symbol", "unknown"
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> PythonKeywords = new[]
    {
        "False", "None", "True", "and", "as", "assert", "async", "await", "break", "case", "class",
        "continue", "def", "del", "elif", "else", "except", "finally", "for", "from", "global",
        "if", "import", "in", "is", "lambda", "match", "nonlocal", "not", "or", "pass", "raise",
        "return", "try", "while", "with", "yield"
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> PythonTypes = new[]
    {
        "Any", "Dict", "List", "Optional", "Sequence", "Set", "Tuple", "Union", "bool", "bytes",
        "dict", "float", "int", "list", "object", "set", "str", "tuple", "type"
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> SqlKeywords = new[]
    {
        "ALL", "ALTER", "AND", "AS", "ASC", "BEGIN", "BETWEEN", "BY", "CASE", "CHECK", "COMMIT",
        "CREATE", "DATABASE", "DEFAULT", "DELETE", "DESC", "DISTINCT", "DROP", "ELSE", "END",
        "EXISTS", "FALSE", "FOREIGN", "FROM", "FULL", "GROUP", "HAVING", "IN", "INDEX", "INNER",
        "INSERT", "INTO", "IS", "JOIN", "KEY", "LEFT", "LIKE", "LIMIT", "NOT", "NULL", "OFFSET",
        "ON", "OR", "ORDER", "OUTER", "PRIMARY", "REFERENCES", "RETURNING", "RIGHT", "ROLLBACK",
        "SELECT", "SET", "TABLE", "THEN", "TRUE", "UNION", "UNIQUE", "UPDATE", "VALUES", "VIEW",
        "WHEN", "WHERE", "WITH"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> SqlTypes = new[]
    {
        "BIGINT", "BLOB", "BOOL", "BOOLEAN", "BYTEA", "CHAR", "DATE", "DATETIME", "DECIMAL",
        "DOUBLE", "FLOAT", "INT", "INTEGER", "JSON", "JSONB", "NUMERIC", "NVARCHAR", "REAL",
        "SMALLINT", "TEXT", "TIME", "TIMESTAMP", "UUID", "VARCHAR"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> CssKeywords = new[]
    {
        "absolute", "auto", "center", "column", "fixed", "flex", "flex-end", "flex-start", "grid",
        "hidden", "important", "inherit", "none", "relative", "row", "scroll", "solid",
        "space-between", "static", "stretch", "transparent", "wrap"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Returns a concise human-readable display label for <paramref name="language"/>.</summary>
    public static string GetLanguageDisplayName(ArcSyntaxLanguage language) => language switch
    {
        ArcSyntaxLanguage.CSharp => "C#",
        ArcSyntaxLanguage.Json => "JSON",
        ArcSyntaxLanguage.Xml => "XML",
        ArcSyntaxLanguage.Css => "CSS",
        ArcSyntaxLanguage.JavaScript => "JavaScript",
        ArcSyntaxLanguage.TypeScript => "TypeScript",
        ArcSyntaxLanguage.Python => "Python",
        ArcSyntaxLanguage.Sql => "SQL",
        ArcSyntaxLanguage.Markdown => "Markdown",
        _ => "Plain Text"
    };

    /// <summary>
    /// Tokenizes a single line of source code into contiguous <see cref="ArcSyntaxSpan"/> segments
    /// covering 100% of characters in <paramref name="line"/> without gaps or overlaps.
    /// </summary>
    public static IReadOnlyList<ArcSyntaxSpan> TokenizeLine(string line, ArcSyntaxLanguage language)
    {
        if (string.IsNullOrEmpty(line))
        {
            return Array.Empty<ArcSyntaxSpan>();
        }

        return language switch
        {
            ArcSyntaxLanguage.CSharp => TokenizeCStyle(line, CSharpKeywords, CSharpTypes, supportVerbatim: true, supportTemplateStrings: false, supportHashPreprocessor: true),
            ArcSyntaxLanguage.JavaScript => TokenizeCStyle(line, JavaScriptKeywords, TypeScriptTypes, supportVerbatim: false, supportTemplateStrings: true, supportHashPreprocessor: false),
            ArcSyntaxLanguage.TypeScript => TokenizeCStyle(line, TypeScriptKeywords, TypeScriptTypes, supportVerbatim: false, supportTemplateStrings: true, supportHashPreprocessor: false),
            ArcSyntaxLanguage.Json => TokenizeJson(line),
            ArcSyntaxLanguage.Xml => TokenizeXml(line),
            ArcSyntaxLanguage.Css => TokenizeCss(line),
            ArcSyntaxLanguage.Python => TokenizePython(line),
            ArcSyntaxLanguage.Sql => TokenizeSql(line),
            ArcSyntaxLanguage.Markdown => TokenizeMarkdown(line),
            _ => [new ArcSyntaxSpan(0, line.Length, ArcSyntaxTokenKind.Plain, line)]
        };
    }

    private static List<ArcSyntaxSpan> TokenizeCStyle(
        string line,
        FrozenSet<string> keywords,
        FrozenSet<string> knownTypes,
        bool supportVerbatim,
        bool supportTemplateStrings,
        bool supportHashPreprocessor)
    {
        var spans = new List<ArcSyntaxSpan>(16);
        var len = line.Length;
        var i = 0;
        var afterDot = false;

        if (supportHashPreprocessor)
        {
            var ws = SkipWhitespace(line, 0);
            if (ws < len && line[ws] == '#')
            {
                if (ws > 0) AddSpan(spans, line, 0, ws, ArcSyntaxTokenKind.Plain);
                AddSpan(spans, line, ws, len - ws, ArcSyntaxTokenKind.Keyword);
                return spans;
            }
        }

        while (i < len)
        {
            var c = line[i];

            if (char.IsWhiteSpace(c))
            {
                var next = SkipWhitespace(line, i);
                AddSpan(spans, line, i, next - i, ArcSyntaxTokenKind.Plain);
                i = next;
                continue;
            }

            // Line comment //
            if (c == '/' && i + 1 < len && line[i + 1] == '/')
            {
                AddSpan(spans, line, i, len - i, ArcSyntaxTokenKind.Comment);
                break;
            }

            // Block comment /* ... */
            if (c == '/' && i + 1 < len && line[i + 1] == '*')
            {
                var close = line.IndexOf("*/", i + 2, StringComparison.Ordinal);
                var end = close >= 0 ? close + 2 : len;
                AddSpan(spans, line, i, end - i, ArcSyntaxTokenKind.Comment);
                i = end;
                afterDot = false;
                continue;
            }

            // C# verbatim / interpolated strings (@"...", $"...", $@"...", @$"...")
            if (supportVerbatim && TryScanPrefixedString(line, i, out var strEnd))
            {
                AddSpan(spans, line, i, strEnd - i, ArcSyntaxTokenKind.StringLiteral);
                i = strEnd;
                afterDot = false;
                continue;
            }

            // Standard strings & char literals
            if (c is '"' or '\'' || (supportTemplateStrings && c == '`'))
            {
                var end = ScanQuotedString(line, i, c);
                AddSpan(spans, line, i, end - i, ArcSyntaxTokenKind.StringLiteral);
                i = end;
                afterDot = false;
                continue;
            }

            // Numeric literals
            if (char.IsAsciiDigit(c) || (c == '.' && i + 1 < len && char.IsAsciiDigit(line[i + 1])))
            {
                var end = ScanNumber(line, i);
                AddSpan(spans, line, i, end - i, ArcSyntaxTokenKind.Number);
                i = end;
                afterDot = false;
                continue;
            }

            // Identifiers, keywords, types, properties
            if (IsIdentifierStart(c))
            {
                var end = ScanIdentifier(line, i);
                var word = line[i..end];
                var kind = ClassifyCStyleWord(word, keywords, knownTypes, afterDot, line, end);
                AddSpan(spans, line, i, end - i, kind);
                i = end;
                afterDot = false;
                continue;
            }

            // Punctuation
            if (IsPunctuation(c))
            {
                AddSpan(spans, line, i, 1, ArcSyntaxTokenKind.Punctuation);
                afterDot = c == '.';
                i++;
                continue;
            }

            // Operators
            if (IsOperatorChar(c))
            {
                var end = ScanOperator(line, i);
                AddSpan(spans, line, i, end - i, ArcSyntaxTokenKind.Operator);
                i = end;
                afterDot = false;
                continue;
            }

            AddSpan(spans, line, i, 1, ArcSyntaxTokenKind.Plain);
            afterDot = false;
            i++;
        }

        return spans;
    }

    private static List<ArcSyntaxSpan> TokenizeJson(string line)
    {
        var spans = new List<ArcSyntaxSpan>(12);
        var len = line.Length;
        var i = 0;

        while (i < len)
        {
            var c = line[i];

            if (char.IsWhiteSpace(c))
            {
                var next = SkipWhitespace(line, i);
                AddSpan(spans, line, i, next - i, ArcSyntaxTokenKind.Plain);
                i = next;
                continue;
            }

            if (c == '"')
            {
                var end = ScanQuotedString(line, i, '"');
                var lookahead = SkipWhitespace(line, end);
                var kind = lookahead < len && line[lookahead] == ':'
                    ? ArcSyntaxTokenKind.Property
                    : ArcSyntaxTokenKind.StringLiteral;
                AddSpan(spans, line, i, end - i, kind);
                i = end;
                continue;
            }

            if (char.IsAsciiDigit(c) || (c == '-' && i + 1 < len && char.IsAsciiDigit(line[i + 1])))
            {
                var start = i;
                if (c == '-') i++;
                var end = ScanNumber(line, i);
                AddSpan(spans, line, start, end - start, ArcSyntaxTokenKind.Number);
                i = end;
                continue;
            }

            if (IsIdentifierStart(c))
            {
                var end = ScanIdentifier(line, i);
                var word = line[i..end];
                var kind = word is "true" or "false" or "null"
                    ? ArcSyntaxTokenKind.Keyword
                    : ArcSyntaxTokenKind.Plain;
                AddSpan(spans, line, i, end - i, kind);
                i = end;
                continue;
            }

            if (c is '{' or '}' or '[' or ']' or ':' or ',')
            {
                AddSpan(spans, line, i, 1, ArcSyntaxTokenKind.Punctuation);
                i++;
                continue;
            }

            AddSpan(spans, line, i, 1, ArcSyntaxTokenKind.Plain);
            i++;
        }

        return spans;
    }

    private static List<ArcSyntaxSpan> TokenizeXml(string line)
    {
        var spans = new List<ArcSyntaxSpan>(16);
        var len = line.Length;
        var i = 0;

        while (i < len)
        {
            // Comment <!-- ... -->
            if (line.AsSpan(i).StartsWith("<!--", StringComparison.Ordinal))
            {
                var close = line.IndexOf("-->", i + 4, StringComparison.Ordinal);
                var end = close >= 0 ? close + 3 : len;
                AddSpan(spans, line, i, end - i, ArcSyntaxTokenKind.Comment);
                i = end;
                continue;
            }

            // Processing instruction / doctype <?...?> or <!...>
            if (line[i] == '<' && i + 1 < len && (line[i + 1] == '?' || line[i + 1] == '!'))
            {
                var close = line.IndexOf('>', i + 2);
                var end = close >= 0 ? close + 1 : len;
                AddSpan(spans, line, i, end - i, ArcSyntaxTokenKind.Keyword);
                i = end;
                continue;
            }

            if (line[i] == '<')
            {
                var openEnd = i + 1 < len && line[i + 1] == '/' ? i + 2 : i + 1;
                AddSpan(spans, line, i, openEnd - i, ArcSyntaxTokenKind.Punctuation);
                i = openEnd;

                // Tag name
                var nameStart = i;
                while (i < len && (char.IsLetterOrDigit(line[i]) || line[i] is '_' or '-' or ':' or '.'))
                {
                    i++;
                }
                if (i > nameStart)
                {
                    AddSpan(spans, line, nameStart, i - nameStart, ArcSyntaxTokenKind.Tag);
                }

                // Inside tag attributes until '>'
                while (i < len)
                {
                    var tc = line[i];
                    if (char.IsWhiteSpace(tc))
                    {
                        var ws = SkipWhitespace(line, i);
                        AddSpan(spans, line, i, ws - i, ArcSyntaxTokenKind.Plain);
                        i = ws;
                        continue;
                    }
                    if (tc == '/' && i + 1 < len && line[i + 1] == '>')
                    {
                        AddSpan(spans, line, i, 2, ArcSyntaxTokenKind.Punctuation);
                        i += 2;
                        break;
                    }
                    if (tc == '>')
                    {
                        AddSpan(spans, line, i, 1, ArcSyntaxTokenKind.Punctuation);
                        i++;
                        break;
                    }
                    if (tc == '=')
                    {
                        AddSpan(spans, line, i, 1, ArcSyntaxTokenKind.Operator);
                        i++;
                        continue;
                    }
                    if (tc is '"' or '\'')
                    {
                        var strEnd = ScanQuotedString(line, i, tc);
                        AddSpan(spans, line, i, strEnd - i, ArcSyntaxTokenKind.StringLiteral);
                        i = strEnd;
                        continue;
                    }
                    if (char.IsLetter(tc) || tc is '_' or ':')
                    {
                        var attrStart = i;
                        while (i < len && (char.IsLetterOrDigit(line[i]) || line[i] is '_' or '-' or ':'))
                        {
                            i++;
                        }
                        AddSpan(spans, line, attrStart, i - attrStart, ArcSyntaxTokenKind.Property);
                        continue;
                    }
                    AddSpan(spans, line, i, 1, ArcSyntaxTokenKind.Plain);
                    i++;
                }
                continue;
            }

            // Text between tags
            var textStart = i;
            while (i < len && line[i] != '<')
            {
                i++;
            }
            AddSpan(spans, line, textStart, i - textStart, ArcSyntaxTokenKind.Plain);
        }

        return spans;
    }

    private static List<ArcSyntaxSpan> TokenizeCss(string line)
    {
        var spans = new List<ArcSyntaxSpan>(12);
        var len = line.Length;
        var i = 0;

        while (i < len)
        {
            var c = line[i];

            if (char.IsWhiteSpace(c))
            {
                var next = SkipWhitespace(line, i);
                AddSpan(spans, line, i, next - i, ArcSyntaxTokenKind.Plain);
                i = next;
                continue;
            }

            if (c == '/' && i + 1 < len && line[i + 1] == '/')
            {
                AddSpan(spans, line, i, len - i, ArcSyntaxTokenKind.Comment);
                break;
            }

            if (c == '/' && i + 1 < len && line[i + 1] == '*')
            {
                var close = line.IndexOf("*/", i + 2, StringComparison.Ordinal);
                var end = close >= 0 ? close + 2 : len;
                AddSpan(spans, line, i, end - i, ArcSyntaxTokenKind.Comment);
                i = end;
                continue;
            }

            if (c == '@')
            {
                var end = i + 1;
                while (end < len && (char.IsLetterOrDigit(line[end]) || line[end] is '-' or '_'))
                {
                    end++;
                }
                AddSpan(spans, line, i, end - i, ArcSyntaxTokenKind.Keyword);
                i = end;
                continue;
            }

            if (c is '"' or '\'')
            {
                var end = ScanQuotedString(line, i, c);
                AddSpan(spans, line, i, end - i, ArcSyntaxTokenKind.StringLiteral);
                i = end;
                continue;
            }

            // Hex color literal #RGB/#RRGGBB or id selector
            if (c == '#')
            {
                var end = i + 1;
                while (end < len && (char.IsLetterOrDigit(line[end]) || line[end] is '-' or '_'))
                {
                    end++;
                }
                var isHex = end - i is 4 or 5 or 7 or 9 && IsAllHex(line.AsSpan(i + 1, end - i - 1));
                AddSpan(spans, line, i, end - i, isHex ? ArcSyntaxTokenKind.Number : ArcSyntaxTokenKind.Tag);
                i = end;
                continue;
            }

            // Class selector .foo
            if (c == '.' && i + 1 < len && (char.IsLetter(line[i + 1]) || line[i + 1] is '_' or '-'))
            {
                var end = i + 1;
                while (end < len && (char.IsLetterOrDigit(line[end]) || line[end] is '-' or '_'))
                {
                    end++;
                }
                AddSpan(spans, line, i, end - i, ArcSyntaxTokenKind.Tag);
                i = end;
                continue;
            }

            // Numeric measurement (e.g. 12px, 0.5em, 100%)
            if (char.IsAsciiDigit(c) || (c == '-' && i + 1 < len && char.IsAsciiDigit(line[i + 1])))
            {
                var start = i;
                if (c == '-') i++;
                var end = ScanNumber(line, i);
                while (end < len && (char.IsAsciiLetter(line[end]) || line[end] == '%'))
                {
                    end++;
                }
                AddSpan(spans, line, start, end - start, ArcSyntaxTokenKind.Number);
                i = end;
                continue;
            }

            if (char.IsLetter(c) || c is '-' or '_')
            {
                var end = i;
                while (end < len && (char.IsLetterOrDigit(line[end]) || line[end] is '-' or '_'))
                {
                    end++;
                }
                var word = line[i..end];
                var lookahead = SkipWhitespace(line, end);
                ArcSyntaxTokenKind kind;
                if (lookahead < len && line[lookahead] == ':')
                {
                    kind = ArcSyntaxTokenKind.Property;
                }
                else if (CssKeywords.Contains(word))
                {
                    kind = ArcSyntaxTokenKind.Keyword;
                }
                else if (lookahead < len && line[lookahead] is '{' or ',')
                {
                    kind = ArcSyntaxTokenKind.Tag;
                }
                else
                {
                    kind = ArcSyntaxTokenKind.Plain;
                }
                AddSpan(spans, line, i, end - i, kind);
                i = end;
                continue;
            }

            if (IsPunctuation(c))
            {
                AddSpan(spans, line, i, 1, ArcSyntaxTokenKind.Punctuation);
                i++;
                continue;
            }

            AddSpan(spans, line, i, 1, IsOperatorChar(c) ? ArcSyntaxTokenKind.Operator : ArcSyntaxTokenKind.Plain);
            i++;
        }

        return spans;
    }

    private static List<ArcSyntaxSpan> TokenizePython(string line)
    {
        var spans = new List<ArcSyntaxSpan>(16);
        var len = line.Length;
        var i = 0;
        var afterDot = false;

        while (i < len)
        {
            var c = line[i];

            if (char.IsWhiteSpace(c))
            {
                var next = SkipWhitespace(line, i);
                AddSpan(spans, line, i, next - i, ArcSyntaxTokenKind.Plain);
                i = next;
                continue;
            }

            if (c == '#')
            {
                AddSpan(spans, line, i, len - i, ArcSyntaxTokenKind.Comment);
                break;
            }

            // Decorator @name
            if (c == '@')
            {
                var end = i + 1;
                while (end < len && (char.IsLetterOrDigit(line[end]) || line[end] is '_' or '.'))
                {
                    end++;
                }
                AddSpan(spans, line, i, end - i, ArcSyntaxTokenKind.Property);
                i = end;
                afterDot = false;
                continue;
            }

            // Prefixed Python string (f"...", r"...", b"...")
            if (c is 'f' or 'F' or 'r' or 'R' or 'b' or 'B' or 'u' or 'U'
                && i + 1 < len && line[i + 1] is '"' or '\'')
            {
                var end = ScanPythonString(line, i + 1);
                AddSpan(spans, line, i, end - i, ArcSyntaxTokenKind.StringLiteral);
                i = end;
                afterDot = false;
                continue;
            }

            if (c is '"' or '\'')
            {
                var end = ScanPythonString(line, i);
                AddSpan(spans, line, i, end - i, ArcSyntaxTokenKind.StringLiteral);
                i = end;
                afterDot = false;
                continue;
            }

            if (char.IsAsciiDigit(c))
            {
                var end = ScanNumber(line, i);
                AddSpan(spans, line, i, end - i, ArcSyntaxTokenKind.Number);
                i = end;
                afterDot = false;
                continue;
            }

            if (IsIdentifierStart(c))
            {
                var end = ScanIdentifier(line, i);
                var word = line[i..end];
                var kind = PythonKeywords.Contains(word)
                    ? ArcSyntaxTokenKind.Keyword
                    : PythonTypes.Contains(word) || IsPascalTypeName(word)
                        ? ArcSyntaxTokenKind.Type
                        : afterDot
                            ? ArcSyntaxTokenKind.Property
                            : ArcSyntaxTokenKind.Plain;
                AddSpan(spans, line, i, end - i, kind);
                i = end;
                afterDot = false;
                continue;
            }

            if (IsPunctuation(c))
            {
                AddSpan(spans, line, i, 1, ArcSyntaxTokenKind.Punctuation);
                afterDot = c == '.';
                i++;
                continue;
            }

            if (IsOperatorChar(c))
            {
                var end = ScanOperator(line, i);
                AddSpan(spans, line, i, end - i, ArcSyntaxTokenKind.Operator);
                i = end;
                afterDot = false;
                continue;
            }

            AddSpan(spans, line, i, 1, ArcSyntaxTokenKind.Plain);
            afterDot = false;
            i++;
        }

        return spans;
    }

    private static List<ArcSyntaxSpan> TokenizeSql(string line)
    {
        var spans = new List<ArcSyntaxSpan>(16);
        var len = line.Length;
        var i = 0;

        while (i < len)
        {
            var c = line[i];

            if (char.IsWhiteSpace(c))
            {
                var next = SkipWhitespace(line, i);
                AddSpan(spans, line, i, next - i, ArcSyntaxTokenKind.Plain);
                i = next;
                continue;
            }

            if (c == '-' && i + 1 < len && line[i + 1] == '-')
            {
                AddSpan(spans, line, i, len - i, ArcSyntaxTokenKind.Comment);
                break;
            }

            if (c == '/' && i + 1 < len && line[i + 1] == '*')
            {
                var close = line.IndexOf("*/", i + 2, StringComparison.Ordinal);
                var end = close >= 0 ? close + 2 : len;
                AddSpan(spans, line, i, end - i, ArcSyntaxTokenKind.Comment);
                i = end;
                continue;
            }

            if (c == '\'')
            {
                var end = i + 1;
                while (end < len)
                {
                    if (line[end] == '\'')
                    {
                        if (end + 1 < len && line[end + 1] == '\'')
                        {
                            end += 2;
                            continue;
                        }
                        end++;
                        break;
                    }
                    end++;
                }
                AddSpan(spans, line, i, end - i, ArcSyntaxTokenKind.StringLiteral);
                i = end;
                continue;
            }

            if (char.IsAsciiDigit(c))
            {
                var end = ScanNumber(line, i);
                AddSpan(spans, line, i, end - i, ArcSyntaxTokenKind.Number);
                i = end;
                continue;
            }

            if (IsIdentifierStart(c))
            {
                var end = ScanIdentifier(line, i);
                var word = line[i..end];
                var kind = SqlKeywords.Contains(word)
                    ? ArcSyntaxTokenKind.Keyword
                    : SqlTypes.Contains(word)
                        ? ArcSyntaxTokenKind.Type
                        : ArcSyntaxTokenKind.Plain;
                AddSpan(spans, line, i, end - i, kind);
                i = end;
                continue;
            }

            if (IsPunctuation(c))
            {
                AddSpan(spans, line, i, 1, ArcSyntaxTokenKind.Punctuation);
                i++;
                continue;
            }

            if (IsOperatorChar(c))
            {
                var end = ScanOperator(line, i);
                AddSpan(spans, line, i, end - i, ArcSyntaxTokenKind.Operator);
                i = end;
                continue;
            }

            AddSpan(spans, line, i, 1, ArcSyntaxTokenKind.Plain);
            i++;
        }

        return spans;
    }

    private static List<ArcSyntaxSpan> TokenizeMarkdown(string line)
    {
        var spans = new List<ArcSyntaxSpan>(10);
        var len = line.Length;
        var ws = SkipWhitespace(line, 0);

        if (ws < len && line.AsSpan(ws).StartsWith("```", StringComparison.Ordinal))
        {
            if (ws > 0) AddSpan(spans, line, 0, ws, ArcSyntaxTokenKind.Plain);
            AddSpan(spans, line, ws, len - ws, ArcSyntaxTokenKind.Comment);
            return spans;
        }

        if (ws < len && line[ws] == '#')
        {
            var hEnd = ws;
            while (hEnd < len && line[hEnd] == '#' && hEnd - ws < 6) hEnd++;
            if (hEnd == len || line[hEnd] is ' ' or '\t')
            {
                if (ws > 0) AddSpan(spans, line, 0, ws, ArcSyntaxTokenKind.Plain);
                AddSpan(spans, line, ws, hEnd - ws, ArcSyntaxTokenKind.Punctuation);
                if (hEnd < len) AddSpan(spans, line, hEnd, len - hEnd, ArcSyntaxTokenKind.Keyword);
                return spans;
            }
        }

        if (ws < len && line[ws] == '>')
        {
            if (ws > 0) AddSpan(spans, line, 0, ws, ArcSyntaxTokenKind.Plain);
            AddSpan(spans, line, ws, 1, ArcSyntaxTokenKind.Punctuation);
            if (ws + 1 < len) AddSpan(spans, line, ws + 1, len - ws - 1, ArcSyntaxTokenKind.Comment);
            return spans;
        }

        var i = 0;
        if (ws < len && line[ws] is '-' or '*' or '+' && ws + 1 < len && line[ws + 1] == ' ')
        {
            if (ws > 0) AddSpan(spans, line, 0, ws, ArcSyntaxTokenKind.Plain);
            AddSpan(spans, line, ws, 1, ArcSyntaxTokenKind.Operator);
            i = ws + 1;
        }

        var plainStart = i;
        while (i < len)
        {
            if (line[i] == '`')
            {
                var close = line.IndexOf('`', i + 1);
                if (close > i)
                {
                    if (i > plainStart) AddSpan(spans, line, plainStart, i - plainStart, ArcSyntaxTokenKind.Plain);
                    AddSpan(spans, line, i, close - i + 1, ArcSyntaxTokenKind.StringLiteral);
                    i = close + 1;
                    plainStart = i;
                    continue;
                }
            }

            if (line[i] == '*' && i + 1 < len && line[i + 1] == '*')
            {
                var close = line.IndexOf("**", i + 2, StringComparison.Ordinal);
                if (close > i + 1)
                {
                    if (i > plainStart) AddSpan(spans, line, plainStart, i - plainStart, ArcSyntaxTokenKind.Plain);
                    AddSpan(spans, line, i, close - i + 2, ArcSyntaxTokenKind.Keyword);
                    i = close + 2;
                    plainStart = i;
                    continue;
                }
            }

            if (line[i] == '[')
            {
                var closeBracket = line.IndexOf(']', i + 1);
                if (closeBracket > i + 1 && closeBracket + 1 < len && line[closeBracket + 1] == '(')
                {
                    var closeParen = line.IndexOf(')', closeBracket + 2);
                    if (closeParen > closeBracket + 1)
                    {
                        if (i > plainStart) AddSpan(spans, line, plainStart, i - plainStart, ArcSyntaxTokenKind.Plain);
                        AddSpan(spans, line, i, closeBracket - i + 1, ArcSyntaxTokenKind.Property);
                        AddSpan(spans, line, closeBracket + 1, closeParen - closeBracket, ArcSyntaxTokenKind.StringLiteral);
                        i = closeParen + 1;
                        plainStart = i;
                        continue;
                    }
                }
            }

            i++;
        }

        if (len > plainStart)
        {
            AddSpan(spans, line, plainStart, len - plainStart, ArcSyntaxTokenKind.Plain);
        }

        return spans;
    }

    private static ArcSyntaxTokenKind ClassifyCStyleWord(
        string word,
        FrozenSet<string> keywords,
        FrozenSet<string> knownTypes,
        bool afterDot,
        string line,
        int wordEnd)
    {
        if (keywords.Contains(word))
        {
            return ArcSyntaxTokenKind.Keyword;
        }
        if (knownTypes.Contains(word))
        {
            return ArcSyntaxTokenKind.Type;
        }
        if (afterDot)
        {
            return ArcSyntaxTokenKind.Property;
        }
        if (IsPascalTypeName(word))
        {
            return ArcSyntaxTokenKind.Type;
        }
        var lookahead = SkipWhitespace(line, wordEnd);
        if (lookahead < line.Length && line[lookahead] == ':' && (lookahead + 1 >= line.Length || line[lookahead + 1] != ':'))
        {
            return ArcSyntaxTokenKind.Property;
        }
        return ArcSyntaxTokenKind.Plain;
    }

    private static bool TryScanPrefixedString(string line, int index, out int end)
    {
        end = index;
        var len = line.Length;
        if (index + 1 < len && line[index] is '@' or '$' && line[index + 1] == '"')
        {
            var isVerbatim = line[index] == '@';
            end = isVerbatim ? ScanVerbatimString(line, index + 1) : ScanQuotedString(line, index + 1, '"');
            return true;
        }
        if (index + 2 < len
            && ((line[index] == '$' && line[index + 1] == '@') || (line[index] == '@' && line[index + 1] == '$'))
            && line[index + 2] == '"')
        {
            end = ScanVerbatimString(line, index + 2);
            return true;
        }
        return false;
    }

    private static int ScanVerbatimString(string line, int quoteIndex)
    {
        var i = quoteIndex + 1;
        while (i < line.Length)
        {
            if (line[i] == '"')
            {
                if (i + 1 < line.Length && line[i + 1] == '"')
                {
                    i += 2;
                    continue;
                }
                return i + 1;
            }
            i++;
        }
        return line.Length;
    }

    private static int ScanPythonString(string line, int quoteIndex)
    {
        var q = line[quoteIndex];
        if (quoteIndex + 2 < line.Length && line[quoteIndex + 1] == q && line[quoteIndex + 2] == q)
        {
            var i = quoteIndex + 3;
            while (i + 2 < line.Length)
            {
                if (line[i] == q && line[i + 1] == q && line[i + 2] == q)
                {
                    return i + 3;
                }
                i++;
            }
            return line.Length;
        }
        return ScanQuotedString(line, quoteIndex, q);
    }

    private static int ScanQuotedString(string line, int quoteIndex, char quote)
    {
        var i = quoteIndex + 1;
        while (i < line.Length)
        {
            if (line[i] == '\\' && i + 1 < line.Length)
            {
                i += 2;
                continue;
            }
            if (line[i] == quote)
            {
                return i + 1;
            }
            i++;
        }
        return line.Length;
    }

    private static int ScanNumber(string line, int start)
    {
        var i = start;
        var len = line.Length;
        if (i + 1 < len && line[i] == '0' && line[i + 1] is 'x' or 'X' or 'b' or 'B')
        {
            i += 2;
            while (i < len && (IsHexDigit(line[i]) || line[i] == '_')) i++;
            return i;
        }

        while (i < len && (char.IsAsciiDigit(line[i]) || line[i] == '_')) i++;
        if (i < len && line[i] == '.' && i + 1 < len && char.IsAsciiDigit(line[i + 1]))
        {
            i++;
            while (i < len && (char.IsAsciiDigit(line[i]) || line[i] == '_')) i++;
        }
        if (i < len && line[i] is 'e' or 'E')
        {
            var exp = i + 1;
            if (exp < len && line[exp] is '+' or '-') exp++;
            if (exp < len && char.IsAsciiDigit(line[exp]))
            {
                i = exp + 1;
                while (i < len && (char.IsAsciiDigit(line[i]) || line[i] == '_')) i++;
            }
        }
        while (i < len && line[i] is 'f' or 'F' or 'd' or 'D' or 'm' or 'M' or 'u' or 'U' or 'l' or 'L')
        {
            i++;
        }
        return i;
    }

    private static int ScanIdentifier(string line, int start)
    {
        var i = start + 1;
        while (i < line.Length && (char.IsLetterOrDigit(line[i]) || line[i] == '_'))
        {
            i++;
        }
        return i;
    }

    private static int ScanOperator(string line, int start)
    {
        if (start + 1 < line.Length)
        {
            var c1 = line[start];
            var c2 = line[start + 1];
            if ((c1 == '=' && c2 is '=' or '>')
                || (c1 == '!' && c2 == '=')
                || (c1 == '<' && c2 is '=' or '<')
                || (c1 == '>' && c2 is '=' or '>')
                || (c1 == '&' && c2 == '&')
                || (c1 == '|' && c2 == '|')
                || (c1 == '?' && c2 == '?')
                || (c1 == '+' && c2 is '+' or '=')
                || (c1 == '-' && c2 is '-' or '=' or '>'))
            {
                return start + 2;
            }
        }
        return start + 1;
    }

    private static int SkipWhitespace(string line, int start)
    {
        var i = start;
        while (i < line.Length && char.IsWhiteSpace(line[i]))
        {
            i++;
        }
        return i;
    }

    private static bool IsIdentifierStart(char c) => char.IsLetter(c) || c == '_';

    private static bool IsPunctuation(char c) => c is '(' or ')' or '{' or '}' or '[' or ']' or ';' or ',' or '.' or ':';

    private static bool IsOperatorChar(char c) => c is '=' or '+' or '-' or '*' or '/' or '%' or '!' or '<' or '>' or '&' or '|' or '^' or '~' or '?';

    private static bool IsHexDigit(char c) => char.IsAsciiDigit(c) || c is (>= 'a' and <= 'f') or (>= 'A' and <= 'F');

    private static bool IsAllHex(ReadOnlySpan<char> chars)
    {
        if (chars.IsEmpty) return false;
        for (var i = 0; i < chars.Length; i++)
        {
            if (!IsHexDigit(chars[i])) return false;
        }
        return true;
    }

    private static bool IsPascalTypeName(string word)
    {
        if (word.Length < 2 || !char.IsAsciiLetterUpper(word[0]))
        {
            return false;
        }
        for (var i = 1; i < word.Length; i++)
        {
            if (char.IsAsciiLetterLower(word[i]))
            {
                return true;
            }
        }
        return false;
    }

    private static void AddSpan(List<ArcSyntaxSpan> spans, string line, int start, int length, ArcSyntaxTokenKind kind)
    {
        if (length <= 0) return;
        if (spans.Count > 0 && spans[^1].Kind == kind && spans[^1].Start + spans[^1].Length == start)
        {
            var prev = spans[^1];
            var combinedLen = prev.Length + length;
            spans[^1] = new ArcSyntaxSpan(prev.Start, combinedLen, kind, line.Substring(prev.Start, combinedLen));
            return;
        }
        spans.Add(new ArcSyntaxSpan(start, length, kind, line.Substring(start, length)));
    }
}
