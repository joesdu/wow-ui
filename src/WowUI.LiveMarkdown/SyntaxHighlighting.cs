using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WowUI.LiveMarkdown;

/// <summary>Lexical token classification emitted by <see cref="SyntaxHighlighter"/>.</summary>
public enum SyntaxTokenKind
{
    /// <summary>Plain unstyled text.</summary>
    Text = 0,
    /// <summary>Language reserved keyword.</summary>
    Keyword = 1,
    /// <summary>Single-line or block comment.</summary>
    Comment = 2,
    /// <summary>Quoted string or character literal.</summary>
    StringLiteral = 3,
    /// <summary>Numeric literal.</summary>
    Number = 4,
    /// <summary>General identifier.</summary>
    Identifier = 5,
    /// <summary>Punctuation symbol.</summary>
    Punctuation = 6,
    /// <summary>Type or class name.</summary>
    Type = 7,
    /// <summary>Object property, JSON key, or CSS property.</summary>
    Property = 8,
    /// <summary>Attribute, decorator, or HTML/XML tag name.</summary>
    Attribute = 9,
    /// <summary>Arithmetic, logical, or comparison operator.</summary>
    Operator = 10,
    /// <summary>Preprocessor directive or macro.</summary>
    Preprocessor = 11,
    /// <summary>Escape sequence inside a literal.</summary>
    Escape = 12,
    /// <summary>Horizontal whitespace run.</summary>
    Whitespace = 13
}

/// <summary>Single highlighted token span within a source buffer or line.</summary>
public sealed record SyntaxTokenSpan(int Start, int Length, SyntaxTokenKind Kind, string Text);

/// <summary>Single syntax-highlighted line produced by <see cref="SyntaxHighlighter.HighlightLines"/>.</summary>
public sealed record SyntaxHighlightedLine(int LineNumber, string RawText, IReadOnlyList<SyntaxTokenSpan> Tokens);

/// <summary>Start/end delimiter pair for strings or block comments.</summary>
public sealed record SyntaxDelimiter(string Start, string End);

/// <summary>Immutable syntax metadata loaded from an <c>.xhsd</c> file or built-in registry.</summary>
public sealed record SyntaxDefinition(
    string Name,
    IReadOnlyList<string> Aliases,
    IReadOnlyList<string> Extensions,
    IReadOnlySet<string> Keywords,
    IReadOnlyList<string> LineComments,
    IReadOnlyList<SyntaxDelimiter> BlockComments,
    IReadOnlyList<SyntaxDelimiter> Strings)
{
    /// <summary>Optional set of built-in/primitive type identifiers.</summary>
    public IReadOnlySet<string> TypeKeywords { get; init; } = ImmutableHashSet<string>.Empty;

    /// <summary>Optional prefix characters indicating preprocessor directives (e.g. <c>#</c> in C/C#).</summary>
    public string? PreprocessorPrefix { get; init; }

    /// <summary>True when keyword matching should ignore ASCII case (e.g. SQL, CSS).</summary>
    public bool CaseInsensitiveKeywords { get; init; }

    /// <summary>True when backslash escapes (<c>\"</c>, <c>\\</c>) apply inside string delimiters (default <see langword="true"/>).</summary>
    public bool SupportBackslashEscape { get; init; } = true;

    /// <summary>Fallback generic syntax definition used for unrecognized languages.</summary>
    public static SyntaxDefinition Generic { get; } = new(
        "generic",
        [],
        [],
        ImmutableHashSet<string>.Empty,
        ["//", "#"],
        [new SyntaxDelimiter("/*", "*/")],
        [new SyntaxDelimiter("\"", "\""), new SyntaxDelimiter("'", "'")]);
}

/// <summary>
/// Built-in syntax highlighting color theme presets aligned with <c>TextMateSharp.Grammars.ThemeName</c>
/// used by <c>LiveMarkdown.Avalonia</c>.
/// </summary>
public enum CodeBlockThemeName
{
    /// <summary>VS Code Dark+ theme (default).</summary>
    DarkPlus = 0,
    /// <summary>VS Code Light+ theme.</summary>
    LightPlus = 1,
    /// <summary>Solarized Dark theme.</summary>
    SolarizedDark = 2,
    /// <summary>Solarized Light theme.</summary>
    SolarizedLight = 3,
    /// <summary>Monokai theme.</summary>
    Monokai = 4,
    /// <summary>Atom One Dark theme.</summary>
    OneDark = 5,
    /// <summary>GitHub Dark theme.</summary>
    GitHubDark = 6,
    /// <summary>GitHub Light theme.</summary>
    GitHubLight = 7,
    /// <summary>Dracula dark theme.</summary>
    Dracula = 8,
    /// <summary>Nord arctic dark theme.</summary>
    Nord = 9,
    /// <summary>Quiet Light theme.</summary>
    QuietLight = 10,
    /// <summary>Abyss deep dark theme.</summary>
    Abyss = 11,
    /// <summary>Kimbie Dark warm theme.</summary>
    KimbieDark = 12,
    /// <summary>Tomorrow Night Blue theme.</summary>
    TomorrowNightBlue = 13,
    /// <summary>High Contrast Dark theme.</summary>
    HighContrastDark = 14,
    /// <summary>High Contrast Light theme.</summary>
    HighContrastLight = 15
}

/// <summary>Immutable RGBA color palette (0xAARRGGBB) for rendering syntax-highlighted <see cref="CodeBlock"/> elements.</summary>
public sealed record CodeBlockColorTheme(
    string Name,
    bool IsDark,
    uint BackgroundRgba,
    uint HeaderBackgroundRgba,
    uint BorderRgba,
    uint ForegroundRgba,
    uint LineNumberRgba,
    uint KeywordRgba,
    uint TypeRgba,
    uint StringRgba,
    uint CommentRgba,
    uint NumberRgba,
    uint IdentifierRgba,
    uint PropertyRgba,
    uint AttributeRgba,
    uint OperatorRgba,
    uint PreprocessorRgba,
    uint PunctuationRgba)
{
    /// <summary>Resolves the foreground RGBA color for <paramref name="kind"/>.</summary>
    public uint GetTokenColor(SyntaxTokenKind kind) => kind switch
    {
        SyntaxTokenKind.Keyword => KeywordRgba,
        SyntaxTokenKind.Type => TypeRgba,
        SyntaxTokenKind.StringLiteral or SyntaxTokenKind.Escape => StringRgba,
        SyntaxTokenKind.Comment => CommentRgba,
        SyntaxTokenKind.Number => NumberRgba,
        SyntaxTokenKind.Identifier => IdentifierRgba,
        SyntaxTokenKind.Property => PropertyRgba,
        SyntaxTokenKind.Attribute => AttributeRgba,
        SyntaxTokenKind.Operator => OperatorRgba,
        SyntaxTokenKind.Preprocessor => PreprocessorRgba,
        SyntaxTokenKind.Punctuation => PunctuationRgba,
        _ => ForegroundRgba
    };
}

/// <summary>
/// Global syntax highlighting facade aligned with <c>LiveMarkdown.Avalonia.SyntaxHighlighting</c>,
/// supporting built-in <see cref="CodeBlockThemeName"/> presets and custom named themes.
/// </summary>
public static class SyntaxHighlighting
{
    private static readonly ConcurrentDictionary<string, CodeBlockColorTheme> CustomThemes = new(StringComparer.Ordinal);

    private static readonly HashSet<string> BuiltInThemeNames =
    [
        with(StringComparer.OrdinalIgnoreCase),
        nameof(CodeBlockThemeName.DarkPlus),
        nameof(CodeBlockThemeName.LightPlus),
        nameof(CodeBlockThemeName.SolarizedDark),
        nameof(CodeBlockThemeName.SolarizedLight),
        nameof(CodeBlockThemeName.Monokai),
        nameof(CodeBlockThemeName.OneDark),
        nameof(CodeBlockThemeName.GitHubDark),
        nameof(CodeBlockThemeName.GitHubLight),
        nameof(CodeBlockThemeName.Dracula),
        nameof(CodeBlockThemeName.Nord),
        nameof(CodeBlockThemeName.QuietLight),
        nameof(CodeBlockThemeName.Abyss),
        nameof(CodeBlockThemeName.KimbieDark),
        nameof(CodeBlockThemeName.TomorrowNightBlue),
        nameof(CodeBlockThemeName.HighContrastDark),
        nameof(CodeBlockThemeName.HighContrastLight)
    ];

    /// <summary>Default syntax definition registry used when no custom registry is supplied.</summary>
    public static SyntaxDefinitionRegistry Registry => SyntaxDefinitionRegistry.Default;

    /// <summary>
    /// Registers a custom code-block color theme under <paramref name="name"/> for use with
    /// <see cref="CodeBlock.CustomColorTheme"/> and <see cref="MarkdownRenderer.CodeBlockCustomColorTheme"/>.
    /// Custom names cannot collide with built-in <see cref="CodeBlockThemeName"/> values.
    /// </summary>
    public static void RegisterCustomTheme(string name, CodeBlockColorTheme theme)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(theme);
        if (BuiltInThemeNames.Contains(name))
        {
            throw new ArgumentException($"Custom theme name '{name}' collides with a built-in CodeBlockThemeName.", nameof(name));
        }

        CustomThemes[name] = theme;
    }

    /// <summary>Unregisters a previously registered custom theme.</summary>
    public static bool UnregisterCustomTheme(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return CustomThemes.TryRemove(name, out _);
    }

    /// <summary>Attempts to retrieve a registered custom theme by <paramref name="name"/>.</summary>
    public static bool TryGetCustomTheme(string? name, out CodeBlockColorTheme theme)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            theme = null!;
            return false;
        }
        return CustomThemes.TryGetValue(name, out theme!);
    }

    /// <summary>Returns the built-in <see cref="CodeBlockColorTheme"/> for <paramref name="themeName"/>.</summary>
    public static CodeBlockColorTheme GetTheme(CodeBlockThemeName themeName) => themeName switch
    {
        CodeBlockThemeName.LightPlus => LightPlusTheme,
        CodeBlockThemeName.SolarizedDark => SolarizedDarkTheme,
        CodeBlockThemeName.SolarizedLight => SolarizedLightTheme,
        CodeBlockThemeName.Monokai => MonokaiTheme,
        CodeBlockThemeName.OneDark => OneDarkTheme,
        CodeBlockThemeName.GitHubDark => GitHubDarkTheme,
        CodeBlockThemeName.GitHubLight => GitHubLightTheme,
        CodeBlockThemeName.Dracula => DraculaTheme,
        CodeBlockThemeName.Nord => NordTheme,
        CodeBlockThemeName.QuietLight => QuietLightTheme,
        CodeBlockThemeName.Abyss => AbyssTheme,
        CodeBlockThemeName.KimbieDark => KimbieDarkTheme,
        CodeBlockThemeName.TomorrowNightBlue => TomorrowNightBlueTheme,
        CodeBlockThemeName.HighContrastDark => HighContrastDarkTheme,
        CodeBlockThemeName.HighContrastLight => HighContrastLightTheme,
        _ => DarkPlusTheme
    };

    /// <summary>Resolves <paramref name="customThemeName"/> if registered; otherwise falls back to <paramref name="themeName"/>.</summary>
    public static CodeBlockColorTheme ResolveTheme(CodeBlockThemeName themeName, string? customThemeName = null)
        => TryGetCustomTheme(customThemeName, out var custom) ? custom : GetTheme(themeName);

    /// <summary>Tokenizes <paramref name="code"/> for <paramref name="language"/> using the default highlighter.</summary>
    public static IReadOnlyList<SyntaxTokenSpan> Highlight(string? language, string code)
        => DefaultHighlighter.Highlight(language, code);

    /// <summary>Tokenizes <paramref name="code"/> line by line for <paramref name="language"/>.</summary>
    public static IReadOnlyList<SyntaxHighlightedLine> HighlightLines(string? language, string code)
        => DefaultHighlighter.HighlightLines(language, code);

    private static readonly SyntaxHighlighter DefaultHighlighter = new(SyntaxDefinitionRegistry.Default);

    private static readonly CodeBlockColorTheme DarkPlusTheme = new(
        "DarkPlus", true,
        0xFF1E1E1Eu, 0xFF252526u, 0xFF3C3C3Cu, 0xFFD4D4D4u, 0xFF858585u,
        0xFF569CD6u, 0xFF4EC9B0u, 0xFFCE9178u, 0xFF6A9955u, 0xFFB5CEA8u,
        0xFF9CDCFEu, 0xFF9CDCFEu, 0xFFDCDCAAu, 0xFFD4D4D4u, 0xFFC586C0u, 0xFFD4D4D4u);

    private static readonly CodeBlockColorTheme LightPlusTheme = new(
        "LightPlus", false,
        0xFFF8F9FAu, 0xFFECEFF1u, 0xFFDADCE0u, 0xFF1F2328u, 0xFF6E7781u,
        0xFF0000FFu, 0xFF267F99u, 0xFFA31515u, 0xFF008000u, 0xFF098658u,
        0xFF001080u, 0xFF001080u, 0xFF795E26u, 0xFF1F2328u, 0xFFAF00DBu, 0xFF383A42u);

    private static readonly CodeBlockColorTheme SolarizedDarkTheme = new(
        "SolarizedDark", true,
        0xFF002B36u, 0xFF073642u, 0xFF1F4E5Au, 0xFF839496u, 0xFF586E75u,
        0xFF859900u, 0xFFB58900u, 0xFF2AA198u, 0xFF586E75u, 0xFFD33682u,
        0xFF268BD2u, 0xFF268BD2u, 0xFFCB4B16u, 0xFF93A1A1u, 0xFFCB4B16u, 0xFF839496u);

    private static readonly CodeBlockColorTheme SolarizedLightTheme = new(
        "SolarizedLight", false,
        0xFFFDF6E3u, 0xFFEEE8D5u, 0xFFDCD5C0u, 0xFF657B83u, 0xFF93A1A1u,
        0xFF859900u, 0xFFB58900u, 0xFF2AA198u, 0xFF93A1A1u, 0xFFD33682u,
        0xFF268BD2u, 0xFF268BD2u, 0xFFCB4B16u, 0xFF586E75u, 0xFFCB4B16u, 0xFF657B83u);

    private static readonly CodeBlockColorTheme MonokaiTheme = new(
        "Monokai", true,
        0xFF272822u, 0xFF1E1F1Cu, 0xFF49483Eu, 0xFFF8F8F2u, 0xFF90908Au,
        0xFFF92672u, 0xFF66D9EFu, 0xFFE6DB74u, 0xFF75715Eu, 0xFFAE81FFu,
        0xFFF8F8F2u, 0xFFA6E22Eu, 0xFFA6E22Eu, 0xFFF92672u, 0xFFAE81FFu, 0xFFF8F8F2u);

    private static readonly CodeBlockColorTheme OneDarkTheme = new(
        "OneDark", true,
        0xFF282C34u, 0xFF21252Bu, 0xFF3E4451u, 0xFFABB2BFu, 0xFF5C6370u,
        0xFFC678DDu, 0xFFE5C07Bu, 0xFF98C379u, 0xFF5C6370u, 0xFFD19A66u,
        0xFFE06C75u, 0xFFE06C75u, 0xFF61AFEFu, 0xFF56B6C2u, 0xFFC678DDu, 0xFFABB2BFu);

    private static readonly CodeBlockColorTheme GitHubDarkTheme = new(
        "GitHubDark", true,
        0xFF0D1117u, 0xFF161B22u, 0xFF30363Du, 0xFFE6EDF3u, 0xFF6E7681u,
        0xFFFF7B72u, 0xFFFFA657u, 0xFFA5D6FFu, 0xFF8B949Eu, 0xFF79C0FFu,
        0xFFE6EDF3u, 0xFF79C0FFu, 0xFFD2A8FFu, 0xFFFF7B72u, 0xFFD2A8FFu, 0xFFE6EDF3u);

    private static readonly CodeBlockColorTheme GitHubLightTheme = new(
        "GitHubLight", false,
        0xFFF6F8FAu, 0xFFEFF2F5u, 0xFFD0D7DEu, 0xFF1F2328u, 0xFF6E7781u,
        0xFFCF222Eu, 0xFF953800u, 0xFF0A3069u, 0xFF6E7781u, 0xFF0550AEu,
        0xFF1F2328u, 0xFF0550AEu, 0xFF8250DFu, 0xFFCF222Eu, 0xFF8250DFu, 0xFF1F2328u);

    private static readonly CodeBlockColorTheme DraculaTheme = new(
        "Dracula", true,
        0xFF282A36u, 0xFF21222Cu, 0xFF44475Au, 0xFFF8F8F2u, 0xFF6272A4u,
        0xFFFF79C6u, 0xFF8BE9FDu, 0xFFF1FA8Cu, 0xFF6272A4u, 0xFFBD93F9u,
        0xFFF8F8F2u, 0xFF50FA7Bu, 0xFF50FA7Bu, 0xFFFF79C6u, 0xFFFFB86Cu, 0xFFF8F8F2u);

    private static readonly CodeBlockColorTheme NordTheme = new(
        "Nord", true,
        0xFF2E3440u, 0xFF3B4252u, 0xFF4C566Au, 0xFFD8DEE9u, 0xFF616E88u,
        0xFF81A1C1u, 0xFF8FBCBBu, 0xFFA3BE8Cu, 0xFF616E88u, 0xFFB48EADu,
        0xFFD8DEE9u, 0xFF88C0D0u, 0xFF88C0D0u, 0xFF81A1C1u, 0xFF5E81ACu, 0xFFECEFF4u);

    private static readonly CodeBlockColorTheme QuietLightTheme = new(
        "QuietLight", false,
        0xFFF5F5F5u, 0xFFEDEDEDu, 0xFFDCDCDCu, 0xFF333333u, 0xFFAAAAAAu,
        0xFF4B69C6u, 0xFF7A3E9Du, 0xFF448C27u, 0xFFAAAAAAu, 0xFF9C5D27u,
        0xFF333333u, 0xFF7A3E9Du, 0xFFAA3731u, 0xFF777777u, 0xFF4B69C6u, 0xFF777777u);

    private static readonly CodeBlockColorTheme AbyssTheme = new(
        "Abyss", true,
        0xFF000C18u, 0xFF051336u, 0xFF2B2B4Au, 0xFF6688CCu, 0xFF406385u,
        0xFF225588u, 0xFFFFEBB5u, 0xFF22AA44u, 0xFF384887u, 0xFFF280D0u,
        0xFF6688CCu, 0xFFDDAA88u, 0xFFDDAA88u, 0xFF225588u, 0xFF9966B8u, 0xFF6688CCu);

    private static readonly CodeBlockColorTheme KimbieDarkTheme = new(
        "KimbieDark", true,
        0xFF221A0Fu, 0xFF362712u, 0xFF51412Cu, 0xFFD3AF86u, 0xFFA57A4Cu,
        0xFF98676Au, 0xFFF06431u, 0xFF889B4Au, 0xFFA57A4Cu, 0xFFF79A32u,
        0xFFD3AF86u, 0xFF8AB1B0u, 0xFF8AB1B0u, 0xFFD3AF86u, 0xFF98676Au, 0xFFD3AF86u);

    private static readonly CodeBlockColorTheme TomorrowNightBlueTheme = new(
        "TomorrowNightBlue", true,
        0xFF002451u, 0xFF001C40u, 0xFF003F8Eu, 0xFFFFFFFFu, 0xFF7285B7u,
        0xFFEBBBFFu, 0xFFFFEEADu, 0xFFD1F1A9u, 0xFF7285B7u, 0xFFFFC58Fu,
        0xFFFFFFFFu, 0xFFBBDAFFu, 0xFFBBDAFFu, 0xFF99FFFFu, 0xFFEBBBFFu, 0xFFFFFFFFu);

    private static readonly CodeBlockColorTheme HighContrastDarkTheme = new(
        "HighContrastDark", true,
        0xFF000000u, 0xFF141414u, 0xFF6FC3DFu, 0xFFFFFFFFu, 0xFFB0B0B0u,
        0xFF569CD6u, 0xFF4EC9B0u, 0xFFCE9178u, 0xFF7CA668u, 0xFFB5CEA8u,
        0xFF9CDCFEu, 0xFF9CDCFEu, 0xFFDCDCAAu, 0xFFD4D4D4u, 0xFFC586C0u, 0xFFFFFFFFu);

    private static readonly CodeBlockColorTheme HighContrastLightTheme = new(
        "HighContrastLight", false,
        0xFFFFFFFFu, 0xFFF3F3F3u, 0xFF0F4A85u, 0xFF000000u, 0xFF444444u,
        0xFF0000FFu, 0xFF185E73u, 0xFFA31515u, 0xFF006600u, 0xFF006633u,
        0xFF000080u, 0xFF000080u, 0xFF5E4200u, 0xFF000000u, 0xFF800080u, 0xFF000000u);
}

/// <summary>Registry for built-in and user-defined <c>.xhsd</c> syntax definitions.</summary>
public sealed class SyntaxDefinitionRegistry
{
    private readonly Dictionary<string, SyntaxDefinition> _definitions = [with(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Shared default registry populated with 27 common programming, configuration, and markup languages.</summary>
    public static SyntaxDefinitionRegistry Default { get; } = CreateDefault();

    /// <summary>Total number of registered keys (names, aliases, and extensions).</summary>
    public int Count => _definitions.Count;

    /// <summary>Registers a <see cref="SyntaxDefinition"/> under its canonical name, aliases, and extensions.</summary>
    public void Register(SyntaxDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var normalized = NormalizeKeywordSetsIfNeeded(definition);
        _definitions[normalized.Name] = normalized;
        foreach (var alias in normalized.Aliases)
        {
            if (!string.IsNullOrWhiteSpace(alias))
            {
                _definitions[alias] = normalized;
            }
        }
        foreach (var extension in normalized.Extensions)
        {
            if (!string.IsNullOrWhiteSpace(extension))
            {
                _definitions[NormalizeExtension(extension)] = normalized;
            }
        }
    }

    /// <summary>Loads and registers a UTF-8 JSON <c>.xhsd</c> syntax definition from a JSON string.</summary>
    public SyntaxDefinition LoadXhsd(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        var dto = JsonSerializer.Deserialize(json, XhsdJsonContext.Default.XhsdDefinitionDto)
            ?? throw new JsonException("The .xhsd definition is empty.");
        var definition = dto.ToDefinition();
        Register(definition);
        return definition;
    }

    /// <summary>Asynchronously loads and registers a UTF-8 JSON <c>.xhsd</c> syntax definition from a stream.</summary>
    public async ValueTask<SyntaxDefinition> LoadXhsdAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var dto = await JsonSerializer.DeserializeAsync(stream, XhsdJsonContext.Default.XhsdDefinitionDto, cancellationToken).ConfigureAwait(false)
            ?? throw new JsonException("The .xhsd definition is empty.");
        var definition = dto.ToDefinition();
        Register(definition);
        return definition;
    }

    /// <summary>Loads and registers a UTF-8 JSON <c>.xhsd</c> definition from a file path.</summary>
    public async ValueTask<SyntaxDefinition> LoadXhsdAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        await using var stream = File.OpenRead(path);
        return await LoadXhsdAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Attempts to resolve a registered definition by language name, alias, file extension, or fence info prefix (<c>ts{1-3}</c>, <c>csharp:Program.cs</c>).</summary>
    public bool TryGet(string languageOrExtension, out SyntaxDefinition definition)
    {
        if (string.IsNullOrWhiteSpace(languageOrExtension))
        {
            definition = null!;
            return false;
        }
        var trimmed = languageOrExtension.Trim();
        if (TryLookupDirect(trimmed, out definition))
        {
            return true;
        }

        // Strip Markdown fence metadata suffixes such as "csharp{1,3-5}" or "ts:src/app.ts"
        var metaCut = trimmed.IndexOfAny(['{', ':', ',', ' ']);
        if (metaCut > 0)
        {
            var head = trimmed[..metaCut].Trim();
            if (head.Length > 0 && TryLookupDirect(head, out definition))
            {
                return true;
            }
        }

        definition = null!;
        return false;
    }

    /// <summary>Resolves <paramref name="language"/> or returns <see cref="SyntaxDefinition.Generic"/> if unknown.</summary>
    public SyntaxDefinition Resolve(string? language)
        => language is not null && TryGet(language, out var definition) ? definition : SyntaxDefinition.Generic;

    private bool TryLookupDirect(string key, out SyntaxDefinition definition)
        => _definitions.TryGetValue(key, out definition!)
           || _definitions.TryGetValue(NormalizeExtension(key), out definition!);

    private static string NormalizeExtension(string value)
        => value.StartsWith('.') ? value : "." + value;

    private static SyntaxDefinition NormalizeKeywordSetsIfNeeded(SyntaxDefinition def)
    {
        if (!def.CaseInsensitiveKeywords)
        {
            return def;
        }

        var kwNeedsRebuild = def.Keywords.Count > 0 && def.Keywords is not HashSet<string> { Comparer: var cmp }
            && def.Keywords is not ImmutableHashSet<string>;
        _ = kwNeedsRebuild;

        // Guarantee OrdinalIgnoreCase lookup even when caller passed an Ordinal set programmatically.
        var kw = new HashSet<string>(def.Keywords, StringComparer.OrdinalIgnoreCase);
        var types = def.TypeKeywords.Count > 0
            ? (IReadOnlySet<string>)new HashSet<string>(def.TypeKeywords, StringComparer.OrdinalIgnoreCase)
            : ImmutableHashSet<string>.Empty;
        return def with { Keywords = kw, TypeKeywords = types };
    }

    private static SyntaxDefinitionRegistry CreateDefault()
    {
        var r = new SyntaxDefinitionRegistry();

        r.Register(new SyntaxDefinition(
            "csharp",
            ["cs", "c#", "dotnet"],
            [".cs", ".csx"],
            new HashSet<string>(StringComparer.Ordinal)
            {
                "abstract", "as", "async", "await", "base", "break", "case", "catch", "checked",
                "class", "const", "continue", "default", "delegate", "do", "else", "enum", "event",
                "explicit", "extern", "false", "finally", "fixed", "for", "foreach", "goto", "if",
                "implicit", "in", "init", "interface", "internal", "is", "lock", "namespace", "new",
                "null", "operator", "out", "override", "params", "partial", "private", "protected",
                "public", "readonly", "record", "ref", "required", "return", "scoped", "sealed",
                "sizeof", "stackalloc", "static", "struct", "switch", "this", "throw", "true", "try",
                "typeof", "unchecked", "unsafe", "using", "var", "virtual", "void", "volatile", "when",
                "where", "while", "with", "yield", "string", "int", "bool", "double", "float", "long",
                "byte", "char", "decimal", "object", "short", "uint", "ulong", "nint", "nuint"
            },
            ["//"],
            [new SyntaxDelimiter("/*", "*/")],
            [new SyntaxDelimiter("\"\"\"", "\"\"\""), new SyntaxDelimiter("\"", "\""), new SyntaxDelimiter("'", "'")])
        {
            TypeKeywords = new HashSet<string>(StringComparer.Ordinal)
            {
                "Task", "ValueTask", "Span", "ReadOnlySpan", "Memory", "ReadOnlyMemory", "List", "Dictionary",
                "ImmutableArray", "StringBuilder", "CancellationToken", "IDisposable", "Action", "Func"
            },
            PreprocessorPrefix = "#"
        });

        r.Register(new SyntaxDefinition(
            "javascript",
            ["js", "jsx", "mjs", "cjs"],
            [".js", ".jsx", ".mjs"],
            new HashSet<string>(StringComparer.Ordinal)
            {
                "async", "await", "break", "case", "catch", "class", "const", "continue", "debugger",
                "default", "delete", "do", "else", "export", "extends", "false", "finally", "for",
                "from", "function", "get", "if", "import", "in", "instanceof", "let", "new", "null",
                "of", "return", "set", "static", "super", "switch", "this", "throw", "true", "try",
                "typeof", "undefined", "var", "void", "while", "with", "yield"
            },
            ["//"],
            [new SyntaxDelimiter("/*", "*/")],
            [new SyntaxDelimiter("`", "`"), new SyntaxDelimiter("\"", "\""), new SyntaxDelimiter("'", "'")]));

        r.Register(new SyntaxDefinition(
            "typescript",
            ["ts", "tsx"],
            [".ts", ".tsx"],
            new HashSet<string>(StringComparer.Ordinal)
            {
                "abstract", "any", "as", "async", "await", "bigint", "boolean", "break", "case", "catch",
                "class", "const", "continue", "declare", "default", "delete", "do", "else", "enum",
                "export", "extends", "false", "finally", "for", "from", "function", "get", "if",
                "implements", "import", "in", "infer", "instanceof", "interface", "is", "keyof", "let",
                "module", "namespace", "never", "new", "null", "number", "object", "of", "override",
                "private", "protected", "public", "readonly", "return", "satisfies", "set", "static",
                "string", "super", "switch", "symbol", "this", "throw", "true", "try", "type", "typeof",
                "undefined", "unknown", "var", "void", "while", "yield"
            },
            ["//"],
            [new SyntaxDelimiter("/*", "*/")],
            [new SyntaxDelimiter("`", "`"), new SyntaxDelimiter("\"", "\""), new SyntaxDelimiter("'", "'")]));

        r.Register(new SyntaxDefinition(
            "python",
            ["py", "python3"],
            [".py"],
            new HashSet<string>(StringComparer.Ordinal)
            {
                "and", "as", "assert", "async", "await", "break", "class", "continue", "def", "del",
                "elif", "else", "except", "False", "finally", "for", "from", "global", "if", "import",
                "in", "is", "lambda", "match", "case", "None", "nonlocal", "not", "or", "pass", "raise",
                "return", "True", "try", "while", "with", "yield", "self"
            },
            ["#"],
            [],
            [new SyntaxDelimiter("\"\"\"", "\"\"\""), new SyntaxDelimiter("'''", "'''"), new SyntaxDelimiter("\"", "\""), new SyntaxDelimiter("'", "'")]));

        r.Register(new SyntaxDefinition(
            "rust",
            ["rs"],
            [".rs"],
            new HashSet<string>(StringComparer.Ordinal)
            {
                "as", "async", "await", "break", "const", "continue", "crate", "dyn", "else", "enum",
                "extern", "false", "fn", "for", "if", "impl", "in", "let", "loop", "match", "mod",
                "move", "mut", "pub", "ref", "return", "self", "Self", "static", "struct", "super",
                "trait", "true", "type", "unsafe", "use", "where", "while"
            },
            ["//"],
            [new SyntaxDelimiter("/*", "*/")],
            [new SyntaxDelimiter("\"", "\"")])
        {
            TypeKeywords = new HashSet<string>(StringComparer.Ordinal)
            {
                "bool", "char", "str", "i8", "i16", "i32", "i64", "i128", "isize",
                "u8", "u16", "u32", "u64", "u128", "usize", "f32", "f64", "String", "Vec", "Option", "Result"
            }
        });

        r.Register(new SyntaxDefinition(
            "go",
            ["golang"],
            [".go"],
            new HashSet<string>(StringComparer.Ordinal)
            {
                "break", "case", "chan", "const", "continue", "default", "defer", "else", "fallthrough",
                "for", "func", "go", "goto", "if", "import", "interface", "map", "package", "range",
                "return", "select", "struct", "switch", "type", "var", "true", "false", "nil", "iota"
            },
            ["//"],
            [new SyntaxDelimiter("/*", "*/")],
            [new SyntaxDelimiter("`", "`"), new SyntaxDelimiter("\"", "\""), new SyntaxDelimiter("'", "'")]));

        r.Register(new SyntaxDefinition(
            "java",
            [],
            [".java"],
            new HashSet<string>(StringComparer.Ordinal)
            {
                "abstract", "assert", "boolean", "break", "byte", "case", "catch", "char", "class",
                "const", "continue", "default", "do", "double", "else", "enum", "extends", "false",
                "final", "finally", "float", "for", "if", "implements", "import", "instanceof", "int",
                "interface", "long", "native", "new", "null", "package", "private", "protected",
                "public", "record", "return", "sealed", "short", "static", "super", "switch",
                "synchronized", "this", "throw", "throws", "transient", "true", "try", "var", "void",
                "volatile", "while", "yield"
            },
            ["//"],
            [new SyntaxDelimiter("/*", "*/")],
            [new SyntaxDelimiter("\"\"\"", "\"\"\""), new SyntaxDelimiter("\"", "\""), new SyntaxDelimiter("'", "'")]));

        r.Register(new SyntaxDefinition(
            "kotlin",
            ["kt", "kts"],
            [".kt", ".kts"],
            new HashSet<string>(StringComparer.Ordinal)
            {
                "as", "break", "class", "companion", "const", "continue", "data", "do", "else", "enum",
                "false", "final", "finally", "for", "fun", "if", "import", "in", "init", "inline",
                "interface", "internal", "is", "lateinit", "null", "object", "open", "operator",
                "override", "package", "private", "protected", "public", "reified", "return", "sealed",
                "super", "suspend", "this", "throw", "true", "try", "typealias", "val", "var", "when", "while"
            },
            ["//"],
            [new SyntaxDelimiter("/*", "*/")],
            [new SyntaxDelimiter("\"\"\"", "\"\"\""), new SyntaxDelimiter("\"", "\""), new SyntaxDelimiter("'", "'")]));

        r.Register(new SyntaxDefinition(
            "swift",
            [],
            [".swift"],
            new HashSet<string>(StringComparer.Ordinal)
            {
                "actor", "as", "async", "await", "break", "case", "catch", "class", "continue", "default",
                "defer", "do", "else", "enum", "extension", "false", "fileprivate", "for", "func", "guard",
                "if", "import", "in", "init", "inout", "internal", "is", "let", "nil", "open", "override",
                "private", "protocol", "public", "repeat", "return", "self", "Self", "some", "static",
                "struct", "switch", "throw", "throws", "true", "try", "typealias", "var", "where", "while"
            },
            ["//"],
            [new SyntaxDelimiter("/*", "*/")],
            [new SyntaxDelimiter("\"\"\"", "\"\"\""), new SyntaxDelimiter("\"", "\"")]));

        r.Register(new SyntaxDefinition(
            "dart",
            ["flutter"],
            [".dart"],
            new HashSet<string>(StringComparer.Ordinal)
            {
                "abstract", "as", "assert", "async", "await", "break", "case", "catch", "class", "const",
                "continue", "default", "do", "dynamic", "else", "enum", "extends", "extension", "external",
                "factory", "false", "final", "finally", "for", "get", "if", "implements", "import", "in",
                "interface", "is", "late", "library", "mixin", "new", "null", "on", "operator", "override",
                "required", "rethrow", "return", "sealed", "set", "static", "super", "switch", "this",
                "throw", "true", "try", "typedef", "var", "void", "when", "while", "with", "yield"
            },
            ["//"],
            [new SyntaxDelimiter("/*", "*/")],
            [new SyntaxDelimiter("\"\"\"", "\"\"\""), new SyntaxDelimiter("'''", "'''"), new SyntaxDelimiter("\"", "\""), new SyntaxDelimiter("'", "'")]));

        r.Register(new SyntaxDefinition(
            "cpp",
            ["c++", "c", "cc", "cxx", "h", "hpp"],
            [".cpp", ".c", ".cc", ".h", ".hpp"],
            new HashSet<string>(StringComparer.Ordinal)
            {
                "alignas", "alignof", "auto", "bool", "break", "case", "catch", "char", "class", "co_await",
                "co_return", "co_yield", "concept", "const", "consteval", "constexpr", "constinit",
                "continue", "default", "delete", "do", "double", "else", "enum", "explicit", "export",
                "extern", "false", "float", "for", "friend", "goto", "if", "inline", "int", "long",
                "mutable", "namespace", "new", "noexcept", "nullptr", "operator", "private", "protected",
                "public", "requires", "return", "short", "signed", "sizeof", "static", "struct", "switch",
                "template", "this", "throw", "true", "try", "typedef", "typename", "union", "unsigned",
                "using", "virtual", "void", "volatile", "while"
            },
            ["//"],
            [new SyntaxDelimiter("/*", "*/")],
            [new SyntaxDelimiter("\"", "\""), new SyntaxDelimiter("'", "'")])
        {
            PreprocessorPrefix = "#"
        });

        r.Register(new SyntaxDefinition(
            "json",
            ["jsonc"],
            [".json", ".jsonc"],
            new HashSet<string>(StringComparer.Ordinal) { "true", "false", "null" },
            ["//"],
            [new SyntaxDelimiter("/*", "*/")],
            [new SyntaxDelimiter("\"", "\"")]));

        r.Register(new SyntaxDefinition(
            "sql",
            ["tsql", "pgsql", "mysql", "sqlite"],
            [".sql"],
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "SELECT", "FROM", "WHERE", "INSERT", "INTO", "VALUES", "UPDATE", "SET", "DELETE",
                "CREATE", "TABLE", "INDEX", "VIEW", "DROP", "ALTER", "ADD", "JOIN", "INNER", "LEFT",
                "RIGHT", "FULL", "OUTER", "ON", "AS", "AND", "OR", "NOT", "IN", "IS", "NULL", "TRUE",
                "FALSE", "ORDER", "BY", "GROUP", "HAVING", "LIMIT", "OFFSET", "DISTINCT", "UNION",
                "ALL", "CASE", "WHEN", "THEN", "ELSE", "END", "PRIMARY", "KEY", "FOREIGN", "REFERENCES",
                "ASC", "DESC", "COUNT", "SUM", "AVG", "MIN", "MAX", "EXISTS", "BETWEEN", "LIKE"
            },
            ["--"],
            [new SyntaxDelimiter("/*", "*/")],
            [new SyntaxDelimiter("'", "'"), new SyntaxDelimiter("\"", "\"")])
        {
            CaseInsensitiveKeywords = true,
            SupportBackslashEscape = false
        });

        r.Register(new SyntaxDefinition(
            "bash",
            ["sh", "shell", "zsh"],
            [".sh", ".bash", ".zsh"],
            new HashSet<string>(StringComparer.Ordinal)
            {
                "if", "then", "else", "elif", "fi", "for", "in", "do", "done", "while", "until",
                "case", "esac", "function", "return", "local", "export", "readonly", "declare",
                "unset", "shift", "break", "continue", "exit", "true", "false", "echo", "cd", "pwd",
                "set", "source", "eval", "exec", "trap"
            },
            ["#"],
            [],
            [new SyntaxDelimiter("\"", "\""), new SyntaxDelimiter("'", "'"), new SyntaxDelimiter("`", "`")]));

        r.Register(new SyntaxDefinition(
            "powershell",
            ["ps1", "pwsh", "ps"],
            [".ps1", ".psm1"],
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "function", "param", "if", "elseif", "else", "switch", "foreach", "for", "while", "do",
                "until", "break", "continue", "return", "try", "catch", "finally", "throw", "class",
                "enum", "using", "begin", "process", "end", "filter", "in", "true", "false", "null"
            },
            ["#"],
            [new SyntaxDelimiter("<#", "#>")],
            [new SyntaxDelimiter("\"", "\""), new SyntaxDelimiter("'", "'")])
        {
            CaseInsensitiveKeywords = true
        });

        r.Register(new SyntaxDefinition(
            "css",
            ["less", "scss"],
            [".css", ".less", ".scss"],
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "important", "inherit", "initial", "unset", "none", "auto", "flex", "grid", "block",
                "inline", "row", "column", "center", "transparent", "solid", "dashed", "hidden", "scroll",
                "absolute", "relative", "fixed", "sticky", "wrap", "nowrap", "keyframes", "media", "import"
            },
            ["//"],
            [new SyntaxDelimiter("/*", "*/")],
            [new SyntaxDelimiter("\"", "\""), new SyntaxDelimiter("'", "'")])
        {
            CaseInsensitiveKeywords = true
        });

        r.Register(new SyntaxDefinition(
            "xml",
            ["html", "htm", "xaml", "axaml", "svg", "csproj", "wowui"],
            [".xml", ".html", ".htm", ".xaml", ".axaml", ".svg", ".csproj", ".wowui"],
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "doctype", "html", "head", "body", "div", "span", "text", "button", "input", "style",
                "script", "template", "svg", "path", "xmlns", "true", "false"
            },
            [],
            [new SyntaxDelimiter("<!--", "-->")],
            [new SyntaxDelimiter("\"", "\""), new SyntaxDelimiter("'", "'")])
        {
            CaseInsensitiveKeywords = true
        });

        r.Register(new SyntaxDefinition(
            "yaml",
            ["yml"],
            [".yaml", ".yml"],
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "true", "false", "null", "yes", "no", "on", "off" },
            ["#"],
            [],
            [new SyntaxDelimiter("\"", "\""), new SyntaxDelimiter("'", "'")])
        {
            CaseInsensitiveKeywords = true
        });

        r.Register(new SyntaxDefinition(
            "toml",
            [],
            [".toml"],
            new HashSet<string>(StringComparer.Ordinal) { "true", "false" },
            ["#"],
            [],
            [new SyntaxDelimiter("\"\"\"", "\"\"\""), new SyntaxDelimiter("'''", "'''"), new SyntaxDelimiter("\"", "\""), new SyntaxDelimiter("'", "'")]));

        r.Register(new SyntaxDefinition(
            "ini",
            ["conf", "cfg", "properties", "env", "dotenv"],
            [".ini", ".conf", ".cfg", ".properties", ".env"],
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "true", "false", "yes", "no", "on", "off" },
            [";", "#"],
            [],
            [new SyntaxDelimiter("\"", "\""), new SyntaxDelimiter("'", "'")])
        {
            CaseInsensitiveKeywords = true
        });

        r.Register(new SyntaxDefinition(
            "dockerfile",
            ["docker"],
            [".dockerfile"],
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "FROM", "AS", "RUN", "CMD", "LABEL", "MAINTAINER", "EXPOSE", "ENV", "ADD", "COPY",
                "ENTRYPOINT", "VOLUME", "USER", "WORKDIR", "ARG", "ONBUILD", "STOPSIGNAL", "HEALTHCHECK", "SHELL"
            },
            ["#"],
            [],
            [new SyntaxDelimiter("\"", "\""), new SyntaxDelimiter("'", "'")])
        {
            CaseInsensitiveKeywords = true
        });

        r.Register(new SyntaxDefinition(
            "lua",
            [],
            [".lua"],
            new HashSet<string>(StringComparer.Ordinal)
            {
                "and", "break", "do", "else", "elseif", "end", "false", "for", "function", "goto",
                "if", "in", "local", "nil", "not", "or", "repeat", "return", "then", "true", "until", "while"
            },
            ["--"],
            [new SyntaxDelimiter("--[[", "]]")],
            [new SyntaxDelimiter("\"", "\""), new SyntaxDelimiter("'", "'")]));

        r.Register(new SyntaxDefinition(
            "ruby",
            ["rb"],
            [".rb"],
            new HashSet<string>(StringComparer.Ordinal)
            {
                "alias", "and", "begin", "break", "case", "class", "def", "defined?", "do", "else",
                "elsif", "end", "ensure", "false", "for", "if", "in", "module", "next", "nil", "not",
                "or", "redo", "rescue", "retry", "return", "self", "super", "then", "true", "undef",
                "unless", "until", "when", "while", "yield", "require"
            },
            ["#"],
            [new SyntaxDelimiter("=begin", "=end")],
            [new SyntaxDelimiter("\"", "\""), new SyntaxDelimiter("'", "'")]));

        r.Register(new SyntaxDefinition(
            "php",
            [],
            [".php"],
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "abstract", "and", "array", "as", "break", "callable", "case", "catch", "class", "clone",
                "const", "continue", "declare", "default", "do", "echo", "else", "elseif", "empty",
                "extends", "false", "final", "finally", "fn", "for", "foreach", "function", "global",
                "if", "implements", "include", "instanceof", "interface", "isset", "match", "namespace",
                "new", "null", "or", "private", "protected", "public", "readonly", "require", "return",
                "self", "static", "switch", "throw", "trait", "true", "try", "unset", "use", "var", "while", "yield"
            },
            ["//", "#"],
            [new SyntaxDelimiter("/*", "*/")],
            [new SyntaxDelimiter("\"", "\""), new SyntaxDelimiter("'", "'")])
        {
            CaseInsensitiveKeywords = true
        });

        r.Register(new SyntaxDefinition(
            "graphql",
            ["gql"],
            [".graphql", ".gql"],
            new HashSet<string>(StringComparer.Ordinal)
            {
                "query", "mutation", "subscription", "fragment", "on", "type", "interface", "union",
                "enum", "input", "scalar", "directive", "extend", "schema", "implements", "true", "false", "null"
            },
            ["#"],
            [],
            [new SyntaxDelimiter("\"\"\"", "\"\"\""), new SyntaxDelimiter("\"", "\"")]));

        r.Register(new SyntaxDefinition(
            "diff",
            ["patch"],
            [".diff", ".patch"],
            ImmutableHashSet<string>.Empty,
            [],
            [],
            []));

        r.Register(new SyntaxDefinition(
            "markdown",
            ["md"],
            [".md", ".markdown"],
            ImmutableHashSet<string>.Empty,
            [],
            [new SyntaxDelimiter("<!--", "-->")],
            [new SyntaxDelimiter("`", "`")]));

        return r;
    }
}

/// <summary>Tokenizes known and unknown fenced languages with escape awareness, multi-line comments, and zero reflection.</summary>
/// <remarks>Creates a new highlighter backed by <paramref name="registry"/> (or <see cref="SyntaxDefinitionRegistry.Default"/>).</remarks>
public sealed class SyntaxHighlighter(SyntaxDefinitionRegistry? registry = null)
{
    private readonly SyntaxDefinitionRegistry _registry = registry ?? SyntaxDefinitionRegistry.Default;

    /// <summary>Tokenizes <paramref name="code"/> into a flat list of non-whitespace <see cref="SyntaxTokenSpan"/> values.</summary>
    public IReadOnlyList<SyntaxTokenSpan> Highlight(string? language, string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        var definition = _registry.Resolve(language);
        var tokens = new List<SyntaxTokenSpan>(Math.Max(8, code.Length / 6));
        Tokenize(definition, code, includeWhitespace: false, tokens);
        return tokens.ToImmutableArray();
    }

    /// <summary>Tokenizes <paramref name="code"/> line by line while preserving whitespace, CRLF accuracy, and multiline block-comment state.</summary>
    public IReadOnlyList<SyntaxHighlightedLine> HighlightLines(string? language, string code)
        => HighlightLinesIncremental(language, code, previousNormalizedCode: null, previousLines: null, previousCleanPrefixLines: 0, out _, out _);

    /// <summary>
    /// Incrementally tokenizes <paramref name="code"/> line by line, reusing committed prefix lines from
    /// <paramref name="previousLines"/> in O(1) when <paramref name="code"/> appends to <paramref name="previousNormalizedCode"/>
    /// and the lexer was in ground state at the prefix boundary.
    /// </summary>
    internal IReadOnlyList<SyntaxHighlightedLine> HighlightLinesIncremental(
        string? language,
        string code,
        string? previousNormalizedCode,
        IReadOnlyList<SyntaxHighlightedLine>? previousLines,
        int previousCleanPrefixLines,
        out string normalizedCode,
        out int cleanPrefixLines)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (code.Length == 0)
        {
            normalizedCode = string.Empty;
            cleanPrefixLines = 0;
            return [];
        }

        normalizedCode = code.Contains('\r')
            ? code.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n')
            : code;

        var reuseLineCount = 0;
        var resumeCharOffset = 0;
        if (!string.IsNullOrEmpty(previousNormalizedCode)
            && previousLines is { Count: > 1 }
            && previousCleanPrefixLines > 0
            && normalizedCode.Length >= previousNormalizedCode.Length
            && normalizedCode.AsSpan().StartsWith(previousNormalizedCode.AsSpan(), StringComparison.Ordinal))
        {
            var candidateReuse = Math.Min(previousCleanPrefixLines, previousLines.Count - 1);
            var offset = 0;
            for (var r = 0; r < candidateReuse; r++)
            {
                offset += previousLines[r].RawText.Length + 1; // +1 for '\n'
            }
            if (offset > 0 && offset <= previousNormalizedCode.Length && normalizedCode[offset - 1] == '\n')
            {
                reuseLineCount = candidateReuse;
                resumeCharOffset = offset;
            }
        }

        var tailCode = resumeCharOffset > 0 ? normalizedCode.Substring(resumeCharOffset) : normalizedCode;
        var definition = _registry.Resolve(language);
        var tailTokens = new List<SyntaxTokenSpan>(Math.Max(16, tailCode.Length / 4));
        Tokenize(definition, tailCode, includeWhitespace: true, tailTokens);

        var rawTailLines = tailCode.Split('\n');
        var totalLineCount = reuseLineCount + rawTailLines.Length;
        var result = ImmutableArray.CreateBuilder<SyntaxHighlightedLine>(totalLineCount);
        for (var r = 0; r < reuseLineCount; r++)
        {
            result.Add(previousLines![r]);
        }

        cleanPrefixLines = reuseLineCount;
        var lineStart = 0;
        var tokIdx = 0;
        for (var tailLineIdx = 0; tailLineIdx < rawTailLines.Length; tailLineIdx++)
        {
            var rawLine = rawTailLines[tailLineIdx];
            var lineEnd = lineStart + rawLine.Length;
            var lineTokens = new List<SyntaxTokenSpan>(8);

            while (tokIdx < tailTokens.Count && tailTokens[tokIdx].Start + tailTokens[tokIdx].Length <= lineStart)
            {
                tokIdx++;
            }

            var probe = tokIdx;
            var crossedLineEnd = false;
            while (probe < tailTokens.Count && tailTokens[probe].Start < lineEnd)
            {
                var tok = tailTokens[probe];
                var segStart = Math.Max(tok.Start, lineStart);
                var segEnd = Math.Min(tok.Start + tok.Length, lineEnd);
                if (segEnd > segStart)
                {
                    var relStart = segStart - lineStart;
                    var len = segEnd - segStart;
                    var sliceText = relStart == 0 && len == tok.Length ? tok.Text : rawLine.Substring(relStart, len);
                    lineTokens.Add(new SyntaxTokenSpan(relStart, len, tok.Kind, sliceText));
                }
                if (tok.Start + tok.Length <= lineEnd)
                {
                    probe++;
                    tokIdx = probe;
                }
                else
                {
                    crossedLineEnd = true;
                    break;
                }
            }

            var globalLineIndex = reuseLineCount + tailLineIdx;
            result.Add(new SyntaxHighlightedLine(globalLineIndex + 1, rawLine, lineTokens.ToImmutableArray()));
            if (!crossedLineEnd && tailLineIdx < rawTailLines.Length - 1)
            {
                cleanPrefixLines = globalLineIndex + 1;
            }
            lineStart = lineEnd + 1; // +1 for '\n'
        }

        return result.MoveToImmutable();
    }

    private static void Tokenize(
        SyntaxDefinition definition,
        string code,
        bool includeWhitespace,
        List<SyntaxTokenSpan> tokens)
    {
        var isCSharp = definition.Name.Equals("csharp", StringComparison.OrdinalIgnoreCase);
        var isJson = definition.Name.Equals("json", StringComparison.OrdinalIgnoreCase);
        var isXml = definition.Name.Equals("xml", StringComparison.OrdinalIgnoreCase);
        var isDiff = definition.Name.Equals("diff", StringComparison.OrdinalIgnoreCase);
        var isIni = definition.Name.Equals("ini", StringComparison.OrdinalIgnoreCase)
            || definition.Name.Equals("toml", StringComparison.OrdinalIgnoreCase);
        var i = 0;
        var atLineStart = true;

        while (i < code.Length)
        {
            var c = code[i];

            if (c is '\r' or '\n')
            {
                atLineStart = true;
                i++;
                continue;
            }

            if (c is ' ' or '\t')
            {
                var wsStart = i;
                while (i < code.Length && (code[i] == ' ' || code[i] == '\t')) i++;
                if (includeWhitespace)
                {
                    Add(tokens, wsStart, i, SyntaxTokenKind.Whitespace, code);
                }
                continue;
            }

            // Diff line-level coloring (+/-/@)
            if (isDiff && atLineStart && (c == '+' || c == '-' || c == '@'))
            {
                var end = code.IndexOf('\n', i);
                if (end < 0) end = code.Length;
                var kind = c switch
                {
                    '+' => SyntaxTokenKind.StringLiteral,
                    '-' => SyntaxTokenKind.Keyword,
                    _ => SyntaxTokenKind.Preprocessor
                };
                Add(tokens, i, end, kind, code);
                i = end;
                atLineStart = false;
                continue;
            }

            // INI/TOML section header [section]
            if (isIni && atLineStart && c == '[')
            {
                var lineEnd = code.IndexOf('\n', i);
                if (lineEnd < 0) lineEnd = code.Length;
                var closeBracket = code.IndexOf(']', i + 1);
                if (closeBracket > i && closeBracket < lineEnd)
                {
                    var end = closeBracket + 1;
                    if (end < lineEnd && code[end] == ']') end++;
                    Add(tokens, i, end, SyntaxTokenKind.Type, code);
                    i = end;
                    atLineStart = false;
                    continue;
                }
            }

            // Preprocessor directive (#if, #include, #region, etc.)
            if (atLineStart
                && !string.IsNullOrEmpty(definition.PreprocessorPrefix)
                && code.AsSpan(i).StartsWith(definition.PreprocessorPrefix, StringComparison.Ordinal))
            {
                var end = i + definition.PreprocessorPrefix.Length;
                while (end < code.Length && (char.IsLetterOrDigit(code[end]) || code[end] == '_')) end++;
                Add(tokens, i, end, SyntaxTokenKind.Preprocessor, code);
                i = end;
                atLineStart = false;
                continue;
            }

            atLineStart = false;

            // C# verbatim and interpolated-verbatim strings (@"G:\wow-ui\", $@"...", @$"...")
            if (isCSharp && TryScanCSharpVerbatimString(code, i, out var verbatimEnd))
            {
                Add(tokens, i, verbatimEnd, SyntaxTokenKind.StringLiteral, code);
                i = verbatimEnd;
                continue;
            }

            // Block comments (checked before line comments so Lua --[[ ]] matches before --)
            var delimiter = FindDelimiter(code, i, definition.BlockComments, out var isBlockComment);
            if (isBlockComment)
            {
                var end = code.IndexOf(delimiter.End, i + delimiter.Start.Length, StringComparison.Ordinal);
                end = end < 0 ? code.Length : end + delimiter.End.Length;
                Add(tokens, i, end, SyntaxTokenKind.Comment, code);
                i = end;
                continue;
            }

            // Line comments
            if (FindPrefix(code, i, definition.LineComments) >= 0)
            {
                var end = code.IndexOf('\n', i);
                if (end < 0) end = code.Length;
                Add(tokens, i, end, SyntaxTokenKind.Comment, code);
                i = end;
                continue;
            }

            // String literals with proper backslash escape handling
            delimiter = FindDelimiter(code, i, definition.Strings, out var isString);
            if (isString)
            {
                var end = ScanStringEnd(code, i, delimiter, definition.SupportBackslashEscape);
                var kind = SyntaxTokenKind.StringLiteral;
                if (isJson && delimiter.Start == "\"")
                {
                    var look = end;
                    while (look < code.Length && (code[look] == ' ' || code[look] == '\t')) look++;
                    if (look < code.Length && code[look] == ':')
                    {
                        kind = SyntaxTokenKind.Property;
                    }
                }
                Add(tokens, i, end, kind, code);
                i = end;
                continue;
            }

            // XML/HTML tags (<tag, </tag)
            if (isXml && c == '<' && i + 1 < code.Length && (char.IsLetter(code[i + 1]) || code[i + 1] == '/'))
            {
                Add(tokens, i, i + 1, SyntaxTokenKind.Punctuation, code);
                i++;
                if (i < code.Length && code[i] == '/')
                {
                    Add(tokens, i, i + 1, SyntaxTokenKind.Punctuation, code);
                    i++;
                }
                var tagStart = i;
                while (i < code.Length && (char.IsLetterOrDigit(code[i]) || code[i] is '-' or '_' or ':')) i++;
                if (i > tagStart)
                {
                    Add(tokens, tagStart, i, SyntaxTokenKind.Keyword, code);
                }
                continue;
            }

            // Decorator / attribute (@component, @override, etc.)
            if (c == '@' && i + 1 < code.Length && (char.IsLetter(code[i + 1]) || code[i + 1] == '_'))
            {
                var end = i + 2;
                while (end < code.Length && (char.IsLetterOrDigit(code[end]) || code[end] is '_' or '-')) end++;
                Add(tokens, i, end, SyntaxTokenKind.Attribute, code);
                i = end;
                continue;
            }

            // Numeric literals (decimal, hex, binary, float, underscores, suffixes)
            if (char.IsDigit(c))
            {
                var end = i + 1;
                while (end < code.Length
                    && (char.IsDigit(code[end])
                        || code[end] is '.' or '_' or 'x' or 'X' or 'b' or 'B' or 'u' or 'U' or 'l' or 'L' or 'f' or 'F' or 'm' or 'M'
                        || (code[end] >= 'a' && code[end] <= 'f')
                        || (code[end] >= 'A' && code[end] <= 'F')))
                {
                    end++;
                }
                Add(tokens, i, end, SyntaxTokenKind.Number, code);
                i = end;
                continue;
            }

            // Identifiers, keywords, built-in types, and PascalCase types
            if (char.IsLetter(c) || c == '_')
            {
                var end = i + 1;
                while (end < code.Length && (char.IsLetterOrDigit(code[end]) || code[end] == '_'))
                {
                    end++;
                }

                var word = code[i..end];
                SyntaxTokenKind kind;
                if (ContainsKeyword(definition.Keywords, word, definition.CaseInsensitiveKeywords))
                {
                    kind = SyntaxTokenKind.Keyword;
                }
                else if (ContainsKeyword(definition.TypeKeywords, word, definition.CaseInsensitiveKeywords))
                {
                    kind = SyntaxTokenKind.Type;
                }
                else if (isXml && end < code.Length && code[end] == '=')
                {
                    kind = SyntaxTokenKind.Attribute;
                }
                else if (isIni && IsFollowedByEquals(code, end))
                {
                    kind = SyntaxTokenKind.Property;
                }
                else if (word.Length > 1 && char.IsUpper(word[0]) && char.IsLower(word[1]))
                {
                    kind = SyntaxTokenKind.Type;
                }
                else
                {
                    kind = SyntaxTokenKind.Identifier;
                }

                Add(tokens, i, end, kind, code);
                i = end;
                continue;
            }

            // Operators vs punctuation
            var opKind = c is '=' or '+' or '-' or '*' or '/' or '%' or '<' or '>' or '!' or '&' or '|' or '^' or '~' or '?'
                ? SyntaxTokenKind.Operator
                : SyntaxTokenKind.Punctuation;
            Add(tokens, i, i + 1, opKind, code);
            i++;
        }
    }

    private static bool TryScanCSharpVerbatimString(string code, int index, out int end)
    {
        end = index;
        var pos = index;
        if (pos + 1 < code.Length && code[pos] == '@' && code[pos + 1] == '"')
        {
            pos += 2;
        }
        else if (pos + 2 < code.Length
            && ((code[pos] == '$' && code[pos + 1] == '@') || (code[pos] == '@' && code[pos + 1] == '$'))
            && code[pos + 2] == '"')
        {
            pos += 3;
        }
        else
        {
            return false;
        }

        // Do not confuse @" with raw string @""" (invalid)
        while (pos < code.Length)
        {
            if (code[pos] == '"')
            {
                if (pos + 1 < code.Length && code[pos + 1] == '"')
                {
                    pos += 2;
                    continue;
                }
                end = pos + 1;
                return true;
            }
            pos++;
        }

        end = code.Length;
        return true;
    }

    private static bool ContainsKeyword(IReadOnlySet<string> set, string word, bool caseInsensitive)
    {
        if (set.Count == 0)
        {
            return false;
        }
        if (set.Contains(word))
        {
            return true;
        }
        if (!caseInsensitive)
        {
            return false;
        }
        foreach (var item in set)
        {
            if (string.Equals(item, word, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsFollowedByEquals(string code, int pos)
    {
        while (pos < code.Length && (code[pos] == ' ' || code[pos] == '\t')) pos++;
        return pos < code.Length && code[pos] == '=';
    }

    private static int ScanStringEnd(string code, int start, SyntaxDelimiter delimiter, bool supportBackslashEscape)
    {
        var pos = start + delimiter.Start.Length;
        var endDelim = delimiter.End;
        var singleLine = delimiter.Start.Length == 1 && delimiter.Start[0] is '"' or '\'';

        while (pos < code.Length)
        {
            if (singleLine && code[pos] == '\n')
            {
                return pos;
            }
            if (supportBackslashEscape && code[pos] == '\\' && pos + 1 < code.Length)
            {
                pos += 2;
                continue;
            }
            if (code.AsSpan(pos).StartsWith(endDelim, StringComparison.Ordinal))
            {
                return pos + endDelim.Length;
            }
            pos++;
        }

        return code.Length;
    }

    private static SyntaxDelimiter FindDelimiter(string text, int index, IReadOnlyList<SyntaxDelimiter> delimiters, out bool found)
    {
        for (var i = 0; i < delimiters.Count; i++)
        {
            var delimiter = delimiters[i];
            if (text.AsSpan(index).StartsWith(delimiter.Start, StringComparison.Ordinal))
            {
                found = true;
                return delimiter;
            }
        }
        found = false;
        return default!;
    }

    private static int FindPrefix(string text, int index, IReadOnlyList<string> prefixes)
    {
        for (var i = 0; i < prefixes.Count; i++)
        {
            if (text.AsSpan(index).StartsWith(prefixes[i], StringComparison.Ordinal))
            {
                return index;
            }
        }
        return -1;
    }

    private static void Add(List<SyntaxTokenSpan> tokens, int start, int end, SyntaxTokenKind kind, string source)
        => tokens.Add(new SyntaxTokenSpan(start, end - start, kind, source[start..end]));
}

internal sealed class XhsdDefinitionDto
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("aliases")] public string[]? Aliases { get; set; }
    [JsonPropertyName("extensions")] public string[]? Extensions { get; set; }
    [JsonPropertyName("keywords")] public string[]? Keywords { get; set; }
    [JsonPropertyName("typeKeywords")] public string[]? TypeKeywords { get; set; }
    [JsonPropertyName("lineComments")] public string[]? LineComments { get; set; }
    [JsonPropertyName("blockComments")] public XhsdDelimiterDto[]? BlockComments { get; set; }
    [JsonPropertyName("strings")] public XhsdDelimiterDto[]? Strings { get; set; }
    [JsonPropertyName("preprocessorPrefix")] public string? PreprocessorPrefix { get; set; }
    [JsonPropertyName("caseInsensitiveKeywords")] public bool CaseInsensitiveKeywords { get; set; }

    public SyntaxDefinition ToDefinition()
    {
        var comparer = CaseInsensitiveKeywords ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        return new SyntaxDefinition(
            Name ?? throw new JsonException("Syntax name is required."),
            Aliases ?? [],
            Extensions ?? [],
            (Keywords ?? []).ToImmutableHashSet(comparer),
            (LineComments ?? []).ToImmutableArray(),
            (BlockComments ?? []).Select(static x => x.ToDelimiter()).ToImmutableArray(),
            (Strings ?? []).Select(static x => x.ToDelimiter()).ToImmutableArray())
        {
            TypeKeywords = (TypeKeywords ?? []).ToImmutableHashSet(comparer),
            PreprocessorPrefix = PreprocessorPrefix,
            CaseInsensitiveKeywords = CaseInsensitiveKeywords
        };
    }
}

internal sealed class XhsdDelimiterDto
{
    [JsonPropertyName("start")] public string? Start { get; set; }
    [JsonPropertyName("end")] public string? End { get; set; }

    public SyntaxDelimiter ToDelimiter() => new(
        Start ?? throw new JsonException("Delimiter start is required."),
        End ?? throw new JsonException("Delimiter end is required."));
}

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(XhsdDefinitionDto))]
internal sealed partial class XhsdJsonContext : JsonSerializerContext;
