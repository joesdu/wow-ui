using System;
using System.Collections.Generic;

namespace WowUI.Compiler.Core;

/// <summary>Token kinds produced by <see cref="WowUiLexer"/> across top-level sections and template markup.</summary>
public enum WowTokenKind
{
    EndOfFile = 0,
    DirectiveKeyword = 1,
    DirectiveBody = 2,
    SectionOpen = 3,
    SectionClose = 4,
    RawSectionBody = 5,
    HtmlComment = 6,
    TagOpen = 7,
    TagSlashOpen = 8,
    TagClose = 9,
    TagSelfClose = 10,
    Identifier = 11,
    Equals = 12,
    StringLiteral = 13,
    BraceExpression = 14,
    ControlKeyword = 15,
    ParenGroup = 16,
    OpenBrace = 17,
    CloseBrace = 18,
    Colon = 19,
    Text = 20,
    Invalid = 21
}

/// <summary>Positioned lexical token carrying exact UTF-16 <see cref="WowSourceSpan"/> coordinates.</summary>
public readonly struct WowToken : IEquatable<WowToken>
{
    public WowTokenKind Kind { get; }
    public string Text { get; }
    public WowSourceSpan Span { get; }

    public int StartOffset => Span.StartOffset;
    public int Length => Span.Length;

    public WowToken(WowTokenKind kind, string text, WowSourceSpan span)
    {
        Kind = kind;
        Text = text ?? string.Empty;
        Span = span;
    }

    public bool Equals(WowToken other)
        => Kind == other.Kind &&
           string.Equals(Text, other.Text, StringComparison.Ordinal) &&
           Span.Equals(other.Span);

    public override bool Equals(object? obj) => obj is WowToken other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            var hash = (int)Kind;
            hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(Text);
            hash = (hash * 397) ^ Span.GetHashCode();
            return hash;
        }
    }

    public static bool operator ==(WowToken left, WowToken right) => left.Equals(right);
    public static bool operator !=(WowToken left, WowToken right) => !left.Equals(right);

    public override string ToString() => $"{Kind}({Text})@{Span}";
}

/// <summary>Parsed attribute inside a section header tag such as <c>&lt;style scoped lang="less" token="ButtonToken"&gt;</c>.</summary>
internal readonly struct WowSectionAttribute
{
    public string Name { get; }
    public string? Value { get; }
    public bool HasValue { get; }
    public WowSourceSpan Span { get; }
    public WowSourceSpan ValueSpan { get; }

    public WowSectionAttribute(string name, string? value, bool hasValue, WowSourceSpan span, WowSourceSpan valueSpan)
    {
        Name = name;
        Value = value;
        HasValue = hasValue;
        Span = span;
        ValueSpan = valueSpan;
    }
}

/// <summary>Parsed top-level section (<c>&lt;script&gt;</c>, <c>&lt;template&gt;</c>, or <c>&lt;style&gt;</c>).</summary>
internal sealed class WowSectionSlice
{
    public string TagName { get; }
    public List<WowSectionAttribute> Attributes { get; }
    public WowSourceSpan OpenTagSpan { get; }
    public WowSourceSpan ContentSpan { get; }
    public WowSourceSpan CloseTagSpan { get; }
    public string Content { get; }
    public bool HasCloseTag { get; }

    public WowSectionSlice(
        string tagName,
        List<WowSectionAttribute> attributes,
        WowSourceSpan openTagSpan,
        WowSourceSpan contentSpan,
        WowSourceSpan closeTagSpan,
        string content,
        bool hasCloseTag)
    {
        TagName = tagName;
        Attributes = attributes;
        OpenTagSpan = openTagSpan;
        ContentSpan = contentSpan;
        CloseTagSpan = closeTagSpan;
        Content = content;
        HasCloseTag = hasCloseTag;
    }
}

/// <summary>Parsed top-level directive line (<c>@namespace</c>, <c>@using</c>, <c>@import</c>, <c>@param</c>).</summary>
internal readonly struct WowTopLevelDirectiveToken
{
    public string Keyword { get; }
    public string Body { get; }
    public int BodyOffset { get; }
    public int BodyLength { get; }
    public WowSourceSpan Span { get; }

    public WowTopLevelDirectiveToken(string keyword, string body, int bodyOffset, int bodyLength, WowSourceSpan span)
    {
        Keyword = keyword;
        Body = body;
        BodyOffset = bodyOffset;
        BodyLength = bodyLength;
        Span = span;
    }
}

/// <summary>Parsed top-level <c>@component Name(...) { ... }</c> declaration slice.</summary>
internal sealed class WowComponentSlice
{
    public WowSourceSpan KeywordSpan { get; }
    public WowSourceSpan HeaderSpan { get; }
    public int HeaderBodyStartOffset { get; }
    public int HeaderBodyEndOffset { get; }
    public bool HasBody { get; }
    public int BodyOpenBraceOffset { get; }
    public int BodyCloseBraceOffset { get; }
    public bool HasCloseBrace { get; }
    public WowSourceSpan BodySpan { get; }
    public WowSourceSpan FullSpan { get; }
    public bool HasReturn { get; }
    public int ReturnKeywordOffset { get; }
    public bool ReturnHasParens { get; }
    public int TemplateStartOffset { get; }
    public int TemplateEndOffset { get; }
    public int ReturnEndOffset { get; }
    public bool ReturnParenUnclosed { get; }
    public int TrailingCodeStartOffset { get; }
    public int TrailingCodeEndOffset { get; }

    public WowComponentSlice(
        WowSourceSpan keywordSpan,
        WowSourceSpan headerSpan,
        int headerBodyStartOffset,
        int headerBodyEndOffset,
        bool hasBody,
        int bodyOpenBraceOffset,
        int bodyCloseBraceOffset,
        bool hasCloseBrace,
        WowSourceSpan bodySpan,
        WowSourceSpan fullSpan,
        bool hasReturn,
        int returnKeywordOffset,
        bool returnHasParens,
        int templateStartOffset,
        int templateEndOffset,
        int returnEndOffset,
        bool returnParenUnclosed,
        int trailingCodeStartOffset,
        int trailingCodeEndOffset)
    {
        KeywordSpan = keywordSpan;
        HeaderSpan = headerSpan;
        HeaderBodyStartOffset = headerBodyStartOffset;
        HeaderBodyEndOffset = headerBodyEndOffset;
        HasBody = hasBody;
        BodyOpenBraceOffset = bodyOpenBraceOffset;
        BodyCloseBraceOffset = bodyCloseBraceOffset;
        HasCloseBrace = hasCloseBrace;
        BodySpan = bodySpan;
        FullSpan = fullSpan;
        HasReturn = hasReturn;
        ReturnKeywordOffset = returnKeywordOffset;
        ReturnHasParens = returnHasParens;
        TemplateStartOffset = templateStartOffset;
        TemplateEndOffset = templateEndOffset;
        ReturnEndOffset = returnEndOffset;
        ReturnParenUnclosed = returnParenUnclosed;
        TrailingCodeStartOffset = trailingCodeStartOffset;
        TrailingCodeEndOffset = trailingCodeEndOffset;
    }
}

/// <summary>
/// Formal positioned lexer for <c>.wowui</c> single-file components.
/// Operates directly on the unmodified UTF-16 source text using <see cref="SourceLineMap"/>
/// so every token, section, and diagnostic preserves exact line/column and offset coordinates.
/// </summary>
public static class WowUiLexer
{
    /// <summary>
    /// Tokenizes a full <c>.wowui</c> file into positioned tokens covering directives, sections, and template markup.
    /// </summary>
    public static IReadOnlyList<WowToken> Tokenize(string source)
    {
        source ??= string.Empty;
        var lineMap = new SourceLineMap(source);
        var diagnostics = new List<WowDiagnostic>();
        var tokens = new List<WowToken>(64);

        ScanTopLevel(source, lineMap, out var directives, out var sections, out var components, diagnostics);

        for (var i = 0; i < directives.Count; i++)
        {
            var d = directives[i];
            var kwSpan = lineMap.GetSpan(d.Span.StartOffset, d.Keyword.Length);
            tokens.Add(new WowToken(WowTokenKind.DirectiveKeyword, d.Keyword, kwSpan));
            if (d.BodyLength > 0)
            {
                tokens.Add(new WowToken(WowTokenKind.DirectiveBody, d.Body, lineMap.GetSpan(d.BodyOffset, d.BodyLength)));
            }
        }

        for (var i = 0; i < components.Count; i++)
        {
            var comp = components[i];
            tokens.Add(new WowToken(WowTokenKind.DirectiveKeyword, "@component", comp.KeywordSpan));
            var hdrLen = Math.Max(0, comp.HeaderBodyEndOffset - comp.HeaderBodyStartOffset);
            if (hdrLen > 0)
            {
                var hdrSpan = lineMap.GetTrimmedSpan(source, comp.HeaderBodyStartOffset, hdrLen);
                if (!hdrSpan.IsEmpty)
                {
                    tokens.Add(new WowToken(
                        WowTokenKind.DirectiveBody,
                        source.Substring(hdrSpan.StartOffset, hdrSpan.Length),
                        hdrSpan));
                }
            }

            if (comp.HasBody)
            {
                tokens.Add(new WowToken(WowTokenKind.OpenBrace, "{", lineMap.GetSpan(comp.BodyOpenBraceOffset, 1)));
                var scriptEnd = comp.HasReturn
                    ? comp.ReturnKeywordOffset
                    : (comp.HasCloseBrace ? comp.BodyCloseBraceOffset : comp.BodySpan.EndOffset);
                var scriptStart = comp.BodyOpenBraceOffset + 1;
                if (scriptEnd > scriptStart)
                {
                    var rawScript = source.Substring(scriptStart, scriptEnd - scriptStart);
                    if (!string.IsNullOrWhiteSpace(rawScript))
                    {
                        tokens.Add(new WowToken(
                            WowTokenKind.RawSectionBody,
                            rawScript,
                            lineMap.GetSpan(scriptStart, scriptEnd - scriptStart)));
                    }
                }

                if (comp.HasReturn && comp.TemplateStartOffset >= 0 && comp.TemplateEndOffset >= comp.TemplateStartOffset)
                {
                    TokenizeTemplateInto(source, comp.TemplateStartOffset, comp.TemplateEndOffset, lineMap, tokens);
                }

                if (comp.HasCloseBrace)
                {
                    tokens.Add(new WowToken(WowTokenKind.CloseBrace, "}", lineMap.GetSpan(comp.BodyCloseBraceOffset, 1)));
                }
            }
        }

        for (var i = 0; i < sections.Count; i++)
        {
            var s = sections[i];
            tokens.Add(new WowToken(
                WowTokenKind.SectionOpen,
                source.Substring(s.OpenTagSpan.StartOffset, s.OpenTagSpan.Length),
                s.OpenTagSpan));

            if (string.Equals(s.TagName, "template", StringComparison.OrdinalIgnoreCase))
            {
                TokenizeTemplateInto(source, s.ContentSpan.StartOffset, s.ContentSpan.EndOffset, lineMap, tokens);
            }
            else if (s.ContentSpan.Length > 0)
            {
                tokens.Add(new WowToken(WowTokenKind.RawSectionBody, s.Content, s.ContentSpan));
            }

            if (s.HasCloseTag)
            {
                tokens.Add(new WowToken(
                    WowTokenKind.SectionClose,
                    source.Substring(s.CloseTagSpan.StartOffset, s.CloseTagSpan.Length),
                    s.CloseTagSpan));
            }
        }

        tokens.Add(new WowToken(WowTokenKind.EndOfFile, string.Empty, lineMap.GetSpan(source.Length, 0)));
        return tokens;
    }

    /// <summary>
    /// Tokenizes a standalone template snippet into positioned template tokens (useful for tests and IDE tooling).
    /// </summary>
    public static IReadOnlyList<WowToken> TokenizeTemplate(string templateSource)
    {
        templateSource ??= string.Empty;
        var lineMap = new SourceLineMap(templateSource);
        var tokens = new List<WowToken>(32);
        TokenizeTemplateInto(templateSource, 0, templateSource.Length, lineMap, tokens);
        tokens.Add(new WowToken(WowTokenKind.EndOfFile, string.Empty, lineMap.GetSpan(templateSource.Length, 0)));
        return tokens;
    }

    internal static void ScanTopLevel(
        string source,
        SourceLineMap lineMap,
        out List<WowTopLevelDirectiveToken> directives,
        out List<WowSectionSlice> sections,
        out List<WowComponentSlice> components,
        List<WowDiagnostic> diagnostics)
    {
        directives = new List<WowTopLevelDirectiveToken>();
        sections = new List<WowSectionSlice>();
        components = new List<WowComponentSlice>();

        var pos = 0;
        var len = source.Length;

        while (pos < len)
        {
            SkipTopLevelWhitespaceAndComments(source, ref pos);
            if (pos >= len) break;

            if (source[pos] == '@')
            {
                if (MatchKeywordAt(source, pos, "@component", out var afterCompKw))
                {
                    var compSlice = ScanComponentDeclaration(source, pos, afterCompKw, lineMap, out var nextPos);
                    components.Add(compSlice);
                    pos = Math.Max(nextPos, pos + 1);
                    continue;
                }

                var lineStart = pos;
                var lineEnd = pos;
                while (lineEnd < len && source[lineEnd] != '\r' && source[lineEnd] != '\n')
                {
                    lineEnd++;
                }

                var trimmedEnd = lineEnd;
                while (trimmedEnd > lineStart && char.IsWhiteSpace(source[trimmedEnd - 1]))
                {
                    trimmedEnd--;
                }

                var kwEnd = lineStart + 1;
                while (kwEnd < trimmedEnd && IsAsciiLetter(source[kwEnd]))
                {
                    kwEnd++;
                }

                var keyword = source.Substring(lineStart, kwEnd - lineStart);
                var bodyStart = kwEnd;
                while (bodyStart < trimmedEnd && (source[bodyStart] == ' ' || source[bodyStart] == '\t'))
                {
                    bodyStart++;
                }

                var bodyLen = Math.Max(0, trimmedEnd - bodyStart);
                var body = bodyLen > 0 ? source.Substring(bodyStart, bodyLen) : string.Empty;
                directives.Add(new WowTopLevelDirectiveToken(
                    keyword,
                    body,
                    bodyStart,
                    bodyLen,
                    lineMap.GetSpan(lineStart, trimmedEnd - lineStart)));

                pos = lineEnd;
                continue;
            }

            if (source[pos] == '<' && TryMatchTopLevelSectionName(source, pos, out var sectionTag, out var tagNameEnd))
            {
                var openStart = pos;
                var attrs = ParseSectionHeaderAttributes(source, tagNameEnd, lineMap, out var openGt, diagnostics);
                if (openGt < 0)
                {
                    var eol = FindLineEnd(source, openStart);
                    diagnostics.Add(new WowDiagnostic(
                        "WOW004",
                        $"Unclosed '<{sectionTag}>' section header.",
                        WowDiagnosticSeverity.Error,
                        lineMap.GetSpan(openStart, Math.Max(1, eol - openStart))));
                    break;
                }

                var openSpan = lineMap.GetSpan(openStart, openGt - openStart + 1);
                var contentStart = openGt + 1;

                var isLess = string.Equals(sectionTag, "style", StringComparison.OrdinalIgnoreCase) &&
                             TryGetStyleLangIsLess(attrs);

                var closeStart = FindMatchingSectionClose(source, contentStart, sectionTag, isLess, out var closeEnd);
                if (closeStart < 0)
                {
                    diagnostics.Add(new WowDiagnostic(
                        "WOW004",
                        $"Unclosed '<{sectionTag}>' section; expected '</{sectionTag}>'.",
                        WowDiagnosticSeverity.Error,
                        openSpan));

                    // Error recovery: slice up to next top-level section or EOF
                    var recoveryEnd = FindNextTopLevelSectionStart(source, contentStart);
                    var contentSpan = lineMap.GetSpan(contentStart, recoveryEnd - contentStart);
                    sections.Add(new WowSectionSlice(
                        sectionTag,
                        attrs,
                        openSpan,
                        contentSpan,
                        WowSourceSpan.Empty,
                        source.Substring(contentStart, recoveryEnd - contentStart),
                        hasCloseTag: false));
                    pos = recoveryEnd;
                }
                else
                {
                    var contentSpan = lineMap.GetSpan(contentStart, closeStart - contentStart);
                    var closeSpan = lineMap.GetSpan(closeStart, closeEnd - closeStart);
                    sections.Add(new WowSectionSlice(
                        sectionTag,
                        attrs,
                        openSpan,
                        contentSpan,
                        closeSpan,
                        source.Substring(contentStart, closeStart - contentStart),
                        hasCloseTag: true));
                    pos = closeEnd;
                }

                continue;
            }

            // Skip any stray top-level line to recover cleanly
            while (pos < len && source[pos] != '\r' && source[pos] != '\n') pos++;
        }
    }

    private static WowComponentSlice ScanComponentDeclaration(
        string source,
        int compStart,
        int afterKw,
        SourceLineMap lineMap,
        out int nextPos)
    {
        var len = source.Length;
        var kwSpan = lineMap.GetSpan(compStart, afterKw - compStart);

        // 1. Scan @component header up to the opening '{' at paren/bracket depth 0
        var pos = afterKw;
        var parenDepth = 0;
        var bracketDepth = 0;
        var bodyOpenBrace = -1;
        var headerEnd = len;

        while (pos < len)
        {
            var c = source[pos];
            if (c == '/' && pos + 1 < len && source[pos + 1] == '/')
            {
                pos += 2;
                while (pos < len && source[pos] != '\r' && source[pos] != '\n') pos++;
                continue;
            }
            if (c == '/' && pos + 1 < len && source[pos + 1] == '*')
            {
                var closeComment = source.IndexOf("*/", pos + 2, StringComparison.Ordinal);
                pos = closeComment >= 0 ? closeComment + 2 : len;
                continue;
            }
            if (TrySkipCSharpStringLiteral(source, ref pos, len))
            {
                continue;
            }
            if (c == '\'')
            {
                SkipCSharpCharLiteral(source, ref pos, len);
                continue;
            }

            if (c == '(') { parenDepth++; pos++; continue; }
            if (c == ')' && parenDepth > 0) { parenDepth--; pos++; continue; }
            if (c == '[') { bracketDepth++; pos++; continue; }
            if (c == ']' && bracketDepth > 0) { bracketDepth--; pos++; continue; }

            if (parenDepth == 0 && bracketDepth == 0)
            {
                if (c == '{')
                {
                    bodyOpenBrace = pos;
                    headerEnd = pos;
                    break;
                }

                if (c == '<' && TryMatchTopLevelSectionName(source, pos, out _, out _))
                {
                    headerEnd = pos;
                    break;
                }

                if (c == '@' && IsLineStart(source, pos) && IsTopLevelDirectiveStart(source, pos))
                {
                    headerEnd = pos;
                    break;
                }
            }

            pos++;
        }

        var headerSpan = lineMap.GetTrimmedSpan(source, compStart, headerEnd - compStart);
        if (bodyOpenBrace < 0)
        {
            nextPos = headerEnd;
            return new WowComponentSlice(
                kwSpan,
                headerSpan,
                afterKw,
                headerEnd,
                hasBody: false,
                bodyOpenBraceOffset: -1,
                bodyCloseBraceOffset: -1,
                hasCloseBrace: false,
                bodySpan: WowSourceSpan.Empty,
                fullSpan: headerSpan,
                hasReturn: false,
                returnKeywordOffset: -1,
                returnHasParens: false,
                templateStartOffset: -1,
                templateEndOffset: -1,
                returnEndOffset: -1,
                returnParenUnclosed: false,
                trailingCodeStartOffset: -1,
                trailingCodeEndOffset: -1);
        }

        // 2. Scan @component body '{ ... }' with full C#-aware lexical state and template-aware return(...) scanning
        pos = bodyOpenBrace + 1;
        var braceDepth = 0;
        parenDepth = 0;
        bracketDepth = 0;
        var bodyCloseBrace = -1;
        var hasReturn = false;
        var returnKwOffset = -1;
        var returnHasParens = false;
        var templateStart = -1;
        var templateEnd = -1;
        var returnEnd = -1;
        var returnParenUnclosed = false;
        var trailingStart = -1;
        var trailingEnd = -1;

        while (pos < len)
        {
            if (char.IsWhiteSpace(source[pos]))
            {
                pos++;
                continue;
            }

            var c = source[pos];
            if (c == '/' && pos + 1 < len && source[pos + 1] == '/')
            {
                pos += 2;
                while (pos < len && source[pos] != '\r' && source[pos] != '\n') pos++;
                continue;
            }
            if (c == '/' && pos + 1 < len && source[pos + 1] == '*')
            {
                var closeComment = source.IndexOf("*/", pos + 2, StringComparison.Ordinal);
                pos = closeComment >= 0 ? closeComment + 2 : len;
                continue;
            }
            if (c == '#' && IsLineStart(source, pos))
            {
                while (pos < len && source[pos] != '\r' && source[pos] != '\n') pos++;
                continue;
            }
            var tokenPos = pos;
            if (TrySkipCSharpStringLiteral(source, ref pos, len))
            {
                if (hasReturn && trailingStart < 0) trailingStart = tokenPos;
                continue;
            }
            if (c == '\'')
            {
                if (hasReturn && trailingStart < 0) trailingStart = tokenPos;
                SkipCSharpCharLiteral(source, ref pos, len);
                continue;
            }

            if (c == '(') { if (hasReturn && trailingStart < 0) trailingStart = pos; parenDepth++; pos++; continue; }
            if (c == ')') { if (hasReturn && trailingStart < 0) trailingStart = pos; if (parenDepth > 0) parenDepth--; pos++; continue; }
            if (c == '[') { if (hasReturn && trailingStart < 0) trailingStart = pos; bracketDepth++; pos++; continue; }
            if (c == ']') { if (hasReturn && trailingStart < 0) trailingStart = pos; if (bracketDepth > 0) bracketDepth--; pos++; continue; }
            if (c == '{') { if (hasReturn && trailingStart < 0) trailingStart = pos; braceDepth++; pos++; continue; }
            if (c == '}')
            {
                if (braceDepth > 0)
                {
                    braceDepth--;
                    pos++;
                    continue;
                }

                bodyCloseBrace = pos;
                if (trailingStart >= 0)
                {
                    trailingEnd = pos;
                }
                pos++;
                break;
            }

            if (!hasReturn && braceDepth == 0 && parenDepth == 0 && bracketDepth == 0 &&
                MatchTopLevelReturnKeyword(source, pos, bodyOpenBrace + 1))
            {
                hasReturn = true;
                returnKwOffset = pos;
                pos += 6; // skip "return"
                SkipCSharpWhitespaceAndComments(source, ref pos, len);

                if (pos < len && source[pos] == '(')
                {
                    returnHasParens = true;
                    templateStart = pos + 1;
                    pos++;
                    var closedParen = SkipTemplateUntilReturnEnd(source, ref pos, len, stopOnCloseParen: true, out templateEnd);
                    if (closedParen && pos < len && source[pos] == ')')
                    {
                        pos++;
                        returnEnd = pos;
                        var afterParen = pos;
                        SkipCSharpWhitespaceAndComments(source, ref afterParen, len);
                        if (afterParen < len && source[afterParen] == ';')
                        {
                            pos = afterParen + 1;
                            returnEnd = pos;
                        }
                    }
                    else
                    {
                        returnParenUnclosed = true;
                        returnEnd = pos;
                    }
                    continue;
                }

                if (pos < len && (source[pos] == '<' || (source[pos] == '@' && TryPeekControlKeyword(source, pos, len, out _, out _))))
                {
                    returnHasParens = false;
                    templateStart = pos;
                    SkipTemplateUntilReturnEnd(source, ref pos, len, stopOnCloseParen: false, out templateEnd);
                    returnEnd = pos;
                    var afterTemplate = pos;
                    SkipCSharpWhitespaceAndComments(source, ref afterTemplate, len);
                    if (afterTemplate < len && source[afterTemplate] == ';')
                    {
                        pos = afterTemplate + 1;
                        returnEnd = pos;
                    }
                    continue;
                }

                // Malformed return (e.g. "return;" or "return 123;") — leave templateStart = -1 so parser emits WOW028
                returnEnd = pos;
                continue;
            }

            if (hasReturn && trailingStart < 0)
            {
                trailingStart = pos;
            }

            // Advance past whole identifier so keywords embedded inside identifiers are never re-matched
            if (IsAsciiLetter(c) || c == '_')
            {
                pos++;
                while (pos < len && IsIdentPart(source[pos])) pos++;
                continue;
            }

            pos++;
        }

        if (trailingStart >= 0 && trailingEnd < 0)
        {
            trailingEnd = pos;
        }

        var bodyEndExclusive = bodyCloseBrace >= 0 ? bodyCloseBrace + 1 : pos;
        var bodySpan = lineMap.GetSpan(bodyOpenBrace, bodyEndExclusive - bodyOpenBrace);
        var fullSpan = lineMap.GetSpan(compStart, bodyEndExclusive - compStart);
        nextPos = bodyEndExclusive;

        return new WowComponentSlice(
            kwSpan,
            headerSpan,
            afterKw,
            headerEnd,
            hasBody: true,
            bodyOpenBraceOffset: bodyOpenBrace,
            bodyCloseBraceOffset: bodyCloseBrace,
            hasCloseBrace: bodyCloseBrace >= 0,
            bodySpan: bodySpan,
            fullSpan: fullSpan,
            hasReturn: hasReturn,
            returnKeywordOffset: returnKwOffset,
            returnHasParens: returnHasParens,
            templateStartOffset: templateStart,
            templateEndOffset: templateEnd,
            returnEndOffset: returnEnd,
            returnParenUnclosed: returnParenUnclosed,
            trailingCodeStartOffset: trailingStart,
            trailingCodeEndOffset: trailingEnd);
    }

    private static bool SkipTemplateUntilReturnEnd(
        string source,
        ref int pos,
        int len,
        bool stopOnCloseParen,
        out int templateEnd)
    {
        // Frame kinds: 0 = open HTML/component element, 1 = control-flow block (@if/@else/@for/@switch { ... })
        var frames = new List<byte>(8);
        var elementTags = new List<string>(8);

        while (pos < len)
        {
            var c = source[pos];

            // HTML comment <!-- ... -->
            if (c == '<' && pos + 3 < len && source[pos + 1] == '!' && source[pos + 2] == '-' && source[pos + 3] == '-')
            {
                var closeComment = source.IndexOf("-->", pos + 4, StringComparison.Ordinal);
                pos = closeComment >= 0 ? closeComment + 3 : len;
                continue;
            }

            if (frames.Count == 0)
            {
                if (char.IsWhiteSpace(c))
                {
                    pos++;
                    continue;
                }

                if (stopOnCloseParen)
                {
                    if (c == ')')
                    {
                        templateEnd = pos;
                        return true;
                    }
                    if (c == '}')
                    {
                        // Missing ')' before closing '}' of @component
                        templateEnd = pos;
                        return false;
                    }
                }
                else
                {
                    if (c == ';' || c == '}')
                    {
                        templateEnd = pos;
                        return true;
                    }
                }

                if (c == '<' && TryMatchTopLevelSectionName(source, pos, out var secTag, out _) &&
                    string.Equals(secTag, "style", StringComparison.OrdinalIgnoreCase))
                {
                    templateEnd = pos;
                    return false;
                }
            }

            // Bail before a top-level <style> block even when recovering from an unclosed tag
            if (c == '<' && IsLineStart(source, pos) &&
                TryMatchTopLevelSectionName(source, pos, out var recoveryTag, out _) &&
                string.Equals(recoveryTag, "style", StringComparison.OrdinalIgnoreCase))
            {
                templateEnd = pos;
                return false;
            }

            // Closing tag </Tag>
            if (c == '<' && pos + 1 < len && source[pos + 1] == '/')
            {
                var nameStart = pos + 2;
                while (nameStart < len && char.IsWhiteSpace(source[nameStart])) nameStart++;
                var nameEnd = nameStart;
                while (nameEnd < len && IsTemplateTagNameChar(source[nameEnd])) nameEnd++;
                var closeName = source.Substring(nameStart, nameEnd - nameStart);
                var gt = FindTemplateTagEnd(source, nameEnd);
                pos = gt >= 0 ? gt + 1 : len;

                PopElementFrame(frames, elementTags, closeName);
                continue;
            }

            // Opening tag <Tag ...> or <Tag ... />
            if (c == '<' && pos + 1 < len && IsTagNameStartChar(source[pos + 1]))
            {
                var nameStart = pos + 1;
                var nameEnd = nameStart;
                while (nameEnd < len && IsTemplateTagNameChar(source[nameEnd])) nameEnd++;
                var openName = source.Substring(nameStart, nameEnd - nameStart);
                var gt = FindTemplateTagEndStopOnLt(source, nameEnd, out var isSelfClosing);
                if (gt < 0)
                {
                    pos = FindLineEnd(source, pos);
                    continue;
                }

                pos = gt + 1;
                if (!isSelfClosing)
                {
                    frames.Add(0);
                    elementTags.Add(openName);
                }
                continue;
            }

            // Control-flow blocks (@if / @else / @for / @switch)
            if (c == '@' && TryPeekControlKeyword(source, pos, len, out var kw, out var kwEnd))
            {
                pos = kwEnd;
                if (kw == "@if" || kw == "@for" || kw == "@switch")
                {
                    SkipTemplateWsAndHtmlComments(source, ref pos, len);
                    if (pos < len && source[pos] == '(')
                    {
                        TrySkipBalancedParens(source, ref pos, len);
                    }
                    SkipTemplateWsAndHtmlComments(source, ref pos, len);
                    if (pos < len && source[pos] == '{')
                    {
                        frames.Add(1);
                        pos++;
                    }
                }
                else if (kw == "@else")
                {
                    SkipTemplateWsAndHtmlComments(source, ref pos, len);
                    if (MatchPlainWord(source, pos, len, "if", out var afterIf))
                    {
                        pos = afterIf;
                        SkipTemplateWsAndHtmlComments(source, ref pos, len);
                        if (pos < len && source[pos] == '(')
                        {
                            TrySkipBalancedParens(source, ref pos, len);
                        }
                        SkipTemplateWsAndHtmlComments(source, ref pos, len);
                    }
                    if (pos < len && source[pos] == '{')
                    {
                        frames.Add(1);
                        pos++;
                    }
                }
                continue;
            }

            // C# interpolation '{expr}'
            if (c == '{')
            {
                if (!TrySkipBalancedBraces(source, ref pos, len))
                {
                    var eol = FindLineEnd(source, pos);
                    pos = eol > pos ? eol : pos + 1;
                }
                continue;
            }

            // Close brace '}' for an active control-flow block
            if (c == '}' && frames.Count > 0 && frames[frames.Count - 1] == 1)
            {
                frames.RemoveAt(frames.Count - 1);
                pos++;

                // Check for immediately following bare 'else' or 'else if (...) {'
                var probe = pos;
                SkipTemplateWsAndHtmlComments(source, ref probe, len);
                if (MatchPlainWord(source, probe, len, "else", out var afterElse))
                {
                    pos = afterElse;
                    SkipTemplateWsAndHtmlComments(source, ref pos, len);
                    if (MatchPlainWord(source, pos, len, "if", out var afterElseIf))
                    {
                        pos = afterElseIf;
                        SkipTemplateWsAndHtmlComments(source, ref pos, len);
                        if (pos < len && source[pos] == '(')
                        {
                            TrySkipBalancedParens(source, ref pos, len);
                        }
                        SkipTemplateWsAndHtmlComments(source, ref pos, len);
                    }
                    if (pos < len && source[pos] == '{')
                    {
                        frames.Add(1);
                        pos++;
                    }
                }
                continue;
            }

            pos++;
        }

        templateEnd = pos;
        return false;
    }

    private static void PopElementFrame(List<byte> frames, List<string> elementTags, string closingTag)
    {
        if (elementTags.Count == 0) return;

        // Match exact open element or unwind to nearest matching ancestor
        var matchTagIdx = -1;
        for (var i = elementTags.Count - 1; i >= 0; i--)
        {
            if (string.Equals(elementTags[i], closingTag, StringComparison.OrdinalIgnoreCase))
            {
                matchTagIdx = i;
                break;
            }
        }

        if (matchTagIdx < 0) return;

        var toPopElements = elementTags.Count - matchTagIdx;
        while (toPopElements > 0 && frames.Count > 0)
        {
            var top = frames[frames.Count - 1];
            frames.RemoveAt(frames.Count - 1);
            if (top == 0)
            {
                elementTags.RemoveAt(elementTags.Count - 1);
                toPopElements--;
            }
        }
    }

    private static int FindTemplateTagEndStopOnLt(string source, int pos, out bool isSelfClosing)
    {
        isSelfClosing = false;
        var len = source.Length;
        while (pos < len)
        {
            var c = source[pos];
            if (c == '"' || c == '\'')
            {
                var q = c;
                pos++;
                while (pos < len && source[pos] != q)
                {
                    if (source[pos] == '\\' && pos + 1 < len && source[pos + 1] == q)
                    {
                        pos += 2;
                        continue;
                    }
                    pos++;
                }
                if (pos < len && source[pos] == q) pos++;
                continue;
            }
            if (c == '{')
            {
                if (!TrySkipBalancedBraces(source, ref pos, len))
                {
                    return -1;
                }
                continue;
            }
            if (c == '<')
            {
                return -1;
            }
            if (c == '/' && pos + 1 < len && source[pos + 1] == '>')
            {
                isSelfClosing = true;
                return pos + 1;
            }
            if (c == '>')
            {
                return pos;
            }
            pos++;
        }
        return -1;
    }

    private static void SkipTemplateWsAndHtmlComments(string source, ref int pos, int len)
    {
        while (pos < len)
        {
            if (char.IsWhiteSpace(source[pos])) { pos++; continue; }
            if (pos + 3 < len && source[pos] == '<' && source[pos + 1] == '!' && source[pos + 2] == '-' && source[pos + 3] == '-')
            {
                var close = source.IndexOf("-->", pos + 4, StringComparison.Ordinal);
                pos = close >= 0 ? close + 3 : len;
                continue;
            }
            break;
        }
    }

    internal static void SkipCSharpWhitespaceAndComments(string source, ref int pos, int len)
    {
        while (pos < len)
        {
            if (char.IsWhiteSpace(source[pos])) { pos++; continue; }
            if (pos + 1 < len && source[pos] == '/' && source[pos + 1] == '/')
            {
                pos += 2;
                while (pos < len && source[pos] != '\r' && source[pos] != '\n') pos++;
                continue;
            }
            if (pos + 1 < len && source[pos] == '/' && source[pos + 1] == '*')
            {
                var close = source.IndexOf("*/", pos + 2, StringComparison.Ordinal);
                pos = close >= 0 && close + 2 <= len ? close + 2 : len;
                continue;
            }
            break;
        }
    }

    private static bool MatchTopLevelReturnKeyword(string source, int pos, int minOffset)
    {
        if (pos + 6 > source.Length) return false;
        if (string.Compare(source, pos, "return", 0, 6, StringComparison.Ordinal) != 0) return false;
        if (pos > minOffset && IsIdentPart(source[pos - 1])) return false;
        if (pos + 6 < source.Length && IsIdentPart(source[pos + 6])) return false;

        // Ignore escaped '@return' or member access '.return' / '::return'
        var prev = pos - 1;
        while (prev >= minOffset && char.IsWhiteSpace(source[prev])) prev--;
        if (prev >= minOffset && (source[prev] == '.' || source[prev] == '@' || source[prev] == ':'))
        {
            return false;
        }

        return true;
    }

    private static bool MatchKeywordAt(string source, int pos, string keyword, out int endPos)
    {
        endPos = pos;
        if (pos + keyword.Length > source.Length) return false;
        if (string.Compare(source, pos, keyword, 0, keyword.Length, StringComparison.Ordinal) != 0) return false;
        var after = pos + keyword.Length;
        if (after < source.Length && IsIdentPart(source[after])) return false;
        endPos = after;
        return true;
    }

    private static bool MatchPlainWord(string source, int pos, int len, string word, out int endPos)
    {
        endPos = pos;
        if (pos + word.Length > len) return false;
        if (string.Compare(source, pos, word, 0, word.Length, StringComparison.Ordinal) != 0) return false;
        var after = pos + word.Length;
        if (after < len && IsIdentPart(source[after])) return false;
        endPos = after;
        return true;
    }

    private static bool IsTopLevelDirectiveStart(string source, int pos)
        => MatchKeywordAt(source, pos, "@component", out _)
           || MatchKeywordAt(source, pos, "@namespace", out _)
           || MatchKeywordAt(source, pos, "@using", out _)
           || MatchKeywordAt(source, pos, "@import", out _)
           || MatchKeywordAt(source, pos, "@param", out _)
           || MatchKeywordAt(source, pos, "@inherits", out _)
           || MatchKeywordAt(source, pos, "@typeparam", out _)
           || MatchKeywordAt(source, pos, "@stylekey", out _)
           || MatchKeywordAt(source, pos, "@codebehind", out _);

    internal static bool IsLineStart(string source, int pos)
    {
        var i = pos - 1;
        while (i >= 0 && (source[i] == ' ' || source[i] == '\t')) i--;
        return i < 0 || source[i] == '\n' || source[i] == '\r';
    }

    private static bool IsTagNameStartChar(char c)
        => IsAsciiLetter(c) || c == '_';

    private static bool IsTemplateTagNameChar(char c)
        => IsAsciiLetter(c) || (c >= '0' && c <= '9') || c == '-' || c == '_' || c == '.';

    private static void SkipTopLevelWhitespaceAndComments(string source, ref int pos)
    {
        var len = source.Length;
        while (pos < len)
        {
            if (char.IsWhiteSpace(source[pos]))
            {
                pos++;
                continue;
            }

            if (pos + 1 < len && source[pos] == '/' && source[pos + 1] == '/')
            {
                pos += 2;
                while (pos < len && source[pos] != '\r' && source[pos] != '\n') pos++;
                continue;
            }

            if (pos + 1 < len && source[pos] == '/' && source[pos + 1] == '*')
            {
                var end = source.IndexOf("*/", pos + 2, StringComparison.Ordinal);
                pos = end >= 0 ? end + 2 : len;
                continue;
            }

            if (pos + 3 < len &&
                source[pos] == '<' && source[pos + 1] == '!' && source[pos + 2] == '-' && source[pos + 3] == '-')
            {
                var end = source.IndexOf("-->", pos + 4, StringComparison.Ordinal);
                pos = end >= 0 ? end + 3 : len;
                continue;
            }

            break;
        }
    }

    private static bool TryMatchTopLevelSectionName(string source, int ltPos, out string tagName, out int tagNameEnd)
    {
        tagName = string.Empty;
        tagNameEnd = ltPos;
        if (ltPos + 1 >= source.Length || source[ltPos] != '<') return false;

        if (MatchSectionKeyword(source, ltPos + 1, "script", out tagNameEnd))
        {
            tagName = "script";
            return true;
        }
        if (MatchSectionKeyword(source, ltPos + 1, "template", out tagNameEnd))
        {
            tagName = "template";
            return true;
        }
        if (MatchSectionKeyword(source, ltPos + 1, "style", out tagNameEnd))
        {
            tagName = "style";
            return true;
        }

        return false;
    }

    private static bool MatchSectionKeyword(string source, int start, string keyword, out int end)
    {
        end = start;
        if (start + keyword.Length > source.Length) return false;
        if (string.Compare(source, start, keyword, 0, keyword.Length, StringComparison.OrdinalIgnoreCase) != 0)
        {
            return false;
        }

        var after = start + keyword.Length;
        if (after < source.Length)
        {
            var c = source[after];
            if (!char.IsWhiteSpace(c) && c != '>' && c != '/') return false;
        }

        end = after;
        return true;
    }

    private static List<WowSectionAttribute> ParseSectionHeaderAttributes(
        string source,
        int pos,
        SourceLineMap lineMap,
        out int gtPos,
        List<WowDiagnostic> diagnostics)
    {
        var attrs = new List<WowSectionAttribute>();
        var len = source.Length;
        gtPos = -1;

        while (pos < len)
        {
            while (pos < len && char.IsWhiteSpace(source[pos])) pos++;
            if (pos >= len) break;

            if (source[pos] == '>')
            {
                gtPos = pos;
                return attrs;
            }
            if (source[pos] == '/' && pos + 1 < len && source[pos + 1] == '>')
            {
                gtPos = pos + 1;
                return attrs;
            }

            var nameStart = pos;
            while (pos < len && !char.IsWhiteSpace(source[pos]) && source[pos] != '=' && source[pos] != '>' && source[pos] != '/')
            {
                pos++;
            }

            if (pos == nameStart)
            {
                pos++;
                continue;
            }

            var name = source.Substring(nameStart, pos - nameStart);
            while (pos < len && char.IsWhiteSpace(source[pos])) pos++;

            if (pos < len && source[pos] == '=')
            {
                pos++;
                while (pos < len && char.IsWhiteSpace(source[pos])) pos++;

                if (pos < len && (source[pos] == '"' || source[pos] == '\''))
                {
                    var quote = source[pos++];
                    var valStart = pos;
                    while (pos < len && source[pos] != quote && source[pos] != '\r' && source[pos] != '\n') pos++;
                    var valEnd = pos;
                    if (pos < len && source[pos] == quote)
                    {
                        pos++;
                    }
                    else
                    {
                        diagnostics.Add(new WowDiagnostic(
                            "WOW004",
                            $"Unterminated attribute quote on '{name}'.",
                            WowDiagnosticSeverity.Error,
                            lineMap.GetSpan(nameStart, Math.Max(1, pos - nameStart))));
                    }

                    var val = source.Substring(valStart, valEnd - valStart);
                    attrs.Add(new WowSectionAttribute(
                        name,
                        val,
                        hasValue: true,
                        span: lineMap.GetSpan(nameStart, pos - nameStart),
                        valueSpan: lineMap.GetSpan(valStart, valEnd - valStart)));
                }
                else
                {
                    var valStart = pos;
                    while (pos < len && !char.IsWhiteSpace(source[pos]) && source[pos] != '>' && source[pos] != '/') pos++;
                    var val = source.Substring(valStart, pos - valStart);
                    attrs.Add(new WowSectionAttribute(
                        name,
                        val,
                        hasValue: true,
                        span: lineMap.GetSpan(nameStart, pos - nameStart),
                        valueSpan: lineMap.GetSpan(valStart, pos - valStart)));
                }
            }
            else
            {
                var nameSpan = lineMap.GetSpan(nameStart, name.Length);
                attrs.Add(new WowSectionAttribute(name, null, hasValue: false, span: nameSpan, valueSpan: nameSpan));
            }
        }

        return attrs;
    }

    private static bool TryGetStyleLangIsLess(List<WowSectionAttribute> attrs)
    {
        for (var i = 0; i < attrs.Count; i++)
        {
            if (string.Equals(attrs[i].Name, "lang", StringComparison.OrdinalIgnoreCase) &&
                attrs[i].HasValue &&
                string.Equals(attrs[i].Value?.Trim(), "less", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static int FindMatchingSectionClose(string source, int start, string tagName, bool isLess, out int closeEnd)
    {
        closeEnd = -1;
        var len = source.Length;
        var pos = start;

        if (string.Equals(tagName, "script", StringComparison.OrdinalIgnoreCase))
        {
            return FindScriptClose(source, start, out closeEnd);
        }

        if (string.Equals(tagName, "style", StringComparison.OrdinalIgnoreCase))
        {
            return FindStyleClose(source, start, isLess, out closeEnd);
        }

        // <template> supports nested <template slot="...">...</template> elements!
        var depth = 1;
        while (pos < len)
        {
            var c = source[pos];
            if (c == '<')
            {
                // HTML comment
                if (pos + 3 < len && source[pos + 1] == '!' && source[pos + 2] == '-' && source[pos + 3] == '-')
                {
                    var end = source.IndexOf("-->", pos + 4, StringComparison.Ordinal);
                    pos = end >= 0 ? end + 3 : len;
                    continue;
                }

                // Closing </template>
                if (pos + 1 < len && source[pos + 1] == '/')
                {
                    if (MatchCloseTag(source, pos, tagName, out var endOfClose))
                    {
                        depth--;
                        if (depth == 0)
                        {
                            closeEnd = endOfClose;
                            return pos;
                        }
                        pos = endOfClose;
                        continue;
                    }
                }
                else if (MatchSectionKeyword(source, pos + 1, tagName, out var afterName))
                {
                    // Nested <template ...>
                    var gt = FindTemplateTagEnd(source, afterName);
                    if (gt >= 0)
                    {
                        var isSelfClosing = gt > afterName && source[gt - 1] == '/';
                        if (!isSelfClosing) depth++;
                        pos = gt + 1;
                        continue;
                    }
                }
            }
            else if (c == '{')
            {
                // Skip balanced C# interpolation expressions inside template attributes/content so "</template>" in a string literal won't end the section
                if (TrySkipBalancedBraces(source, ref pos, len))
                {
                    continue;
                }
            }

            pos++;
        }

        return -1;
    }

    private static int FindScriptClose(string source, int start, out int closeEnd)
    {
        closeEnd = -1;
        var len = source.Length;
        var pos = start;

        while (pos < len)
        {
            var c = source[pos];
            if (c == '/' && pos + 1 < len && source[pos + 1] == '/')
            {
                pos += 2;
                while (pos < len && source[pos] != '\r' && source[pos] != '\n') pos++;
                continue;
            }
            if (c == '/' && pos + 1 < len && source[pos + 1] == '*')
            {
                var end = source.IndexOf("*/", pos + 2, StringComparison.Ordinal);
                pos = end >= 0 ? end + 2 : len;
                continue;
            }
            if (c == '\'' && pos + 1 < len)
            {
                SkipCSharpCharLiteral(source, ref pos, len);
                continue;
            }
            if (TrySkipCSharpStringLiteral(source, ref pos, len))
            {
                continue;
            }
            if (c == '<' && pos + 1 < len && source[pos + 1] == '/' &&
                MatchCloseTag(source, pos, "script", out var endOfClose))
            {
                closeEnd = endOfClose;
                return pos;
            }
            pos++;
        }

        return -1;
    }

    private static int FindStyleClose(string source, int start, bool isLess, out int closeEnd)
    {
        closeEnd = -1;
        var len = source.Length;
        var pos = start;
        var parenDepth = 0;

        while (pos < len)
        {
            var c = source[pos];
            if (c == '/' && pos + 1 < len && source[pos + 1] == '*')
            {
                var end = source.IndexOf("*/", pos + 2, StringComparison.Ordinal);
                pos = end >= 0 ? end + 2 : len;
                continue;
            }
            if (isLess && parenDepth == 0 && c == '/' && pos + 1 < len && source[pos + 1] == '/')
            {
                pos += 2;
                while (pos < len && source[pos] != '\r' && source[pos] != '\n') pos++;
                continue;
            }
            if (c == '"' || c == '\'')
            {
                var q = c;
                pos++;
                while (pos < len)
                {
                    if (source[pos] == '\\' && pos + 1 < len) { pos += 2; continue; }
                    if (source[pos] == q) { pos++; break; }
                    pos++;
                }
                continue;
            }
            if (c == '(') { parenDepth++; pos++; continue; }
            if (c == ')' && parenDepth > 0) { parenDepth--; pos++; continue; }
            if (c == '<' && pos + 1 < len && source[pos + 1] == '/' &&
                MatchCloseTag(source, pos, "style", out var endOfClose))
            {
                closeEnd = endOfClose;
                return pos;
            }
            pos++;
        }

        return -1;
    }

    private static bool MatchCloseTag(string source, int ltPos, string tagName, out int endPos)
    {
        endPos = ltPos;
        var pos = ltPos + 2; // skip "</"
        while (pos < source.Length && char.IsWhiteSpace(source[pos])) pos++;
        if (pos + tagName.Length > source.Length) return false;
        if (string.Compare(source, pos, tagName, 0, tagName.Length, StringComparison.OrdinalIgnoreCase) != 0)
        {
            return false;
        }
        pos += tagName.Length;
        while (pos < source.Length && char.IsWhiteSpace(source[pos])) pos++;
        if (pos < source.Length && source[pos] == '>')
        {
            endPos = pos + 1;
            return true;
        }
        return false;
    }

    private static int FindTemplateTagEnd(string source, int pos)
    {
        var len = source.Length;
        var inQuote = '\0';
        var braceDepth = 0;
        while (pos < len)
        {
            var c = source[pos];
            if (inQuote != '\0')
            {
                if (c == '\\' && pos + 1 < len) { pos += 2; continue; }
                if (c == inQuote) inQuote = '\0';
                pos++;
                continue;
            }
            if (c == '"' || c == '\'') inQuote = c;
            else if (c == '{') braceDepth++;
            else if (c == '}' && braceDepth > 0) braceDepth--;
            else if (c == '>' && braceDepth == 0) return pos;
            pos++;
        }
        return -1;
    }

    private static int FindNextTopLevelSectionStart(string source, int start)
    {
        var len = source.Length;
        for (var i = start; i < len; i++)
        {
            if (source[i] == '<' && TryMatchTopLevelSectionName(source, i, out _, out _))
            {
                return i;
            }
        }
        return len;
    }

    internal static int FindLineEnd(string source, int start)
    {
        var i = start;
        while (i < source.Length && source[i] != '\r' && source[i] != '\n') i++;
        return i;
    }

    internal static bool TrySkipCSharpStringLiteral(string source, ref int pos, int end)
    {
        if (pos >= end) return false;
        var c = source[pos];

        if (c == '"')
        {
            SkipCSharpString(source, ref pos, end, isVerbatim: false, dollarCount: 0);
            return true;
        }
        if (c == '@' && pos + 1 < end && source[pos + 1] == '"')
        {
            pos++;
            SkipCSharpString(source, ref pos, end, isVerbatim: true, dollarCount: 0);
            return true;
        }
        if (((c == '@' && pos + 2 < end && source[pos + 1] == '$') ||
             (c == '$' && pos + 2 < end && source[pos + 1] == '@')) &&
            source[pos + 2] == '"')
        {
            pos += 2;
            SkipCSharpString(source, ref pos, end, isVerbatim: true, dollarCount: 1);
            return true;
        }
        if (c == '$')
        {
            var scan = pos;
            while (scan < end && source[scan] == '$') scan++;
            var dollarCount = scan - pos;
            if (scan < end && source[scan] == '"')
            {
                pos = scan;
                SkipCSharpString(source, ref pos, end, isVerbatim: false, dollarCount: dollarCount);
                return true;
            }
        }
        return false;
    }

    internal static void SkipCSharpString(string source, ref int pos, int end, bool isVerbatim, int dollarCount = 0)
    {
        // Check C# raw string literal """...""" (including interpolated $"""...""" / $$"""...""")
        if (!isVerbatim && pos + 2 < end && source[pos] == '"' && source[pos + 1] == '"' && source[pos + 2] == '"')
        {
            var quoteCount = 0;
            while (pos < end && source[pos] == '"') { quoteCount++; pos++; }
            while (pos < end)
            {
                if (dollarCount > 0 && source[pos] == '{')
                {
                    var braceRun = 0;
                    while (pos + braceRun < end && source[pos + braceRun] == '{') braceRun++;
                    pos += braceRun;
                    if (braceRun >= dollarCount)
                    {
                        SkipCSharpInterpolationHole(source, ref pos, end, closingBraceCount: dollarCount);
                    }
                    continue;
                }

                if (source[pos] == '"')
                {
                    var run = 0;
                    while (pos < end && source[pos] == '"') { run++; pos++; }
                    if (run >= quoteCount) return;
                }
                else
                {
                    pos++;
                }
            }
            return;
        }

        pos++; // skip opening '"'
        while (pos < end)
        {
            var c = source[pos];
            if (dollarCount > 0 && c == '{')
            {
                if (pos + 1 < end && source[pos + 1] == '{')
                {
                    pos += 2;
                    continue;
                }
                pos++; // consume '{'
                SkipCSharpInterpolationHole(source, ref pos, end, closingBraceCount: 1);
                continue;
            }
            if (dollarCount > 0 && c == '}' && pos + 1 < end && source[pos + 1] == '}')
            {
                pos += 2;
                continue;
            }

            if (isVerbatim)
            {
                if (c == '"')
                {
                    if (pos + 1 < end && source[pos + 1] == '"') { pos += 2; continue; }
                    pos++;
                    return;
                }
            }
            else
            {
                if (c == '\\' && pos + 1 < end) { pos += 2; continue; }
                if (c == '"') { pos++; return; }
            }
            pos++;
        }
    }

    private static void SkipCSharpInterpolationHole(string source, ref int pos, int end, int closingBraceCount)
    {
        var braceDepth = 0;
        var parenDepth = 0;
        var bracketDepth = 0;
        var ternaryDepth = 0;

        while (pos < end)
        {
            var c = source[pos];

            if (c == '/' && pos + 1 < end && source[pos + 1] == '/')
            {
                pos += 2;
                while (pos < end && source[pos] != '\r' && source[pos] != '\n') pos++;
                continue;
            }
            if (c == '/' && pos + 1 < end && source[pos + 1] == '*')
            {
                var closeComment = source.IndexOf("*/", pos + 2, StringComparison.Ordinal);
                pos = closeComment >= 0 && closeComment + 2 <= end ? closeComment + 2 : end;
                continue;
            }
            if (TrySkipCSharpStringLiteral(source, ref pos, end))
            {
                continue;
            }
            if (c == '\'')
            {
                SkipCSharpCharLiteral(source, ref pos, end);
                continue;
            }

            if (c == '(') { parenDepth++; pos++; continue; }
            if (c == ')' && parenDepth > 0) { parenDepth--; pos++; continue; }
            if (c == '[') { bracketDepth++; pos++; continue; }
            if (c == ']' && bracketDepth > 0) { bracketDepth--; pos++; continue; }
            if (c == '{') { braceDepth++; pos++; continue; }

            if (c == '?' && parenDepth == 0 && bracketDepth == 0 && braceDepth == 0)
            {
                // Skip null-conditional '?.' / '?[' and null-coalescing '??'
                if (pos + 1 < end && (source[pos + 1] == '.' || source[pos + 1] == '[' || source[pos + 1] == '?'))
                {
                    pos += 2;
                    continue;
                }
                ternaryDepth++;
                pos++;
                continue;
            }

            if (c == ':' && parenDepth == 0 && bracketDepth == 0 && braceDepth == 0)
            {
                // Skip alias qualifier '::'
                if (pos + 1 < end && source[pos + 1] == ':')
                {
                    pos += 2;
                    continue;
                }
                if (ternaryDepth > 0)
                {
                    ternaryDepth--;
                    pos++;
                    continue;
                }

                // Format specifier: everything until closingBraceCount consecutive '}' (ignoring escaped '}}')
                pos++;
                while (pos < end)
                {
                    if (source[pos] == '}')
                    {
                        var closeRun = 0;
                        while (pos + closeRun < end && source[pos + closeRun] == '}') closeRun++;
                        if (closingBraceCount == 1 && closeRun >= 2 && closeRun % 2 == 0)
                        {
                            pos += closeRun;
                            continue;
                        }
                        if (closeRun >= closingBraceCount)
                        {
                            pos += closingBraceCount;
                            return;
                        }
                        pos += closeRun;
                        continue;
                    }
                    pos++;
                }
                return;
            }

            if (c == '}')
            {
                if (braceDepth > 0)
                {
                    braceDepth--;
                    pos++;
                    continue;
                }

                var closeRun = 0;
                while (pos + closeRun < end && source[pos + closeRun] == '}') closeRun++;
                if (closeRun >= closingBraceCount)
                {
                    pos += closingBraceCount;
                    return;
                }
                pos += closeRun;
                continue;
            }

            pos++;
        }
    }

    internal static void SkipCSharpCharLiteral(string source, ref int pos, int end)
    {
        pos++; // skip opening '\''
        while (pos < end)
        {
            var c = source[pos];
            if (c == '\\' && pos + 1 < end) { pos += 2; continue; }
            if (c == '\'') { pos++; return; }
            if (c == '\r' || c == '\n') return;
            pos++;
        }
    }

    internal static bool TrySkipBalancedBraces(string source, ref int pos, int end)
    {
        if (pos >= end || source[pos] != '{') return false;
        var cursor = pos + 1;
        var depth = 1;

        while (cursor < end && depth > 0)
        {
            var c = source[cursor];
            if (c == '/' && cursor + 1 < end && source[cursor + 1] == '/')
            {
                cursor += 2;
                while (cursor < end && source[cursor] != '\r' && source[cursor] != '\n') cursor++;
                continue;
            }
            if (c == '/' && cursor + 1 < end && source[cursor + 1] == '*')
            {
                var closeComment = source.IndexOf("*/", cursor + 2, StringComparison.Ordinal);
                cursor = closeComment >= 0 && closeComment + 2 <= end ? closeComment + 2 : end;
                continue;
            }
            if (TrySkipCSharpStringLiteral(source, ref cursor, end))
            {
                continue;
            }
            if (c == '\'')
            {
                SkipCSharpCharLiteral(source, ref cursor, end);
                continue;
            }
            if (c == '{') depth++;
            else if (c == '}') depth--;
            cursor++;
        }

        if (depth == 0)
        {
            pos = cursor;
            return true;
        }
        return false;
    }

    private static void TokenizeTemplateInto(
        string source,
        int start,
        int end,
        SourceLineMap lineMap,
        List<WowToken> tokens)
    {
        var pos = start;
        while (pos < end)
        {
            var c = source[pos];

            if (char.IsWhiteSpace(c))
            {
                pos++;
                continue;
            }

            // HTML comment
            if (c == '<' && pos + 3 < end && source[pos + 1] == '!' && source[pos + 2] == '-' && source[pos + 3] == '-')
            {
                var cStart = pos;
                var closeIdx = source.IndexOf("-->", pos + 4, StringComparison.Ordinal);
                pos = closeIdx >= 0 && closeIdx + 3 <= end ? closeIdx + 3 : end;
                tokens.Add(new WowToken(
                    WowTokenKind.HtmlComment,
                    source.Substring(cStart, pos - cStart),
                    lineMap.GetSpan(cStart, pos - cStart)));
                continue;
            }

            // Tag open or close
            if (c == '<')
            {
                if (pos + 1 < end && source[pos + 1] == '/')
                {
                    tokens.Add(new WowToken(WowTokenKind.TagSlashOpen, "</", lineMap.GetSpan(pos, 2)));
                    pos += 2;
                    TokenizeTagInterior(source, ref pos, end, lineMap, tokens);
                }
                else
                {
                    tokens.Add(new WowToken(WowTokenKind.TagOpen, "<", lineMap.GetSpan(pos, 1)));
                    pos++;
                    TokenizeTagInterior(source, ref pos, end, lineMap, tokens);
                }
                continue;
            }

            // Control-flow keyword
            if (c == '@' && TryPeekControlKeyword(source, pos, end, out var kw, out var kwEnd))
            {
                tokens.Add(new WowToken(WowTokenKind.ControlKeyword, kw, lineMap.GetSpan(pos, kwEnd - pos)));
                pos = kwEnd;
                continue;
            }

            if (c == '(')
            {
                var pStart = pos;
                if (TrySkipBalancedParens(source, ref pos, end))
                {
                    tokens.Add(new WowToken(WowTokenKind.ParenGroup, source.Substring(pStart, pos - pStart), lineMap.GetSpan(pStart, pos - pStart)));
                    continue;
                }
            }

            if (c == '{')
            {
                var bStart = pos;
                if (TrySkipBalancedBraces(source, ref pos, end))
                {
                    tokens.Add(new WowToken(WowTokenKind.BraceExpression, source.Substring(bStart, pos - bStart), lineMap.GetSpan(bStart, pos - bStart)));
                    continue;
                }
                tokens.Add(new WowToken(WowTokenKind.OpenBrace, "{", lineMap.GetSpan(pos, 1)));
                pos++;
                continue;
            }

            if (c == '}')
            {
                tokens.Add(new WowToken(WowTokenKind.CloseBrace, "}", lineMap.GetSpan(pos, 1)));
                pos++;
                continue;
            }

            // Text run
            var textStart = pos;
            while (pos < end)
            {
                var tc = source[pos];
                if (tc == '<' || tc == '{' || tc == '}') break;
                if (tc == '@' && TryPeekControlKeyword(source, pos, end, out _, out _)) break;
                pos++;
            }

            var textLen = pos - textStart;
            if (textLen > 0)
            {
                tokens.Add(new WowToken(
                    WowTokenKind.Text,
                    source.Substring(textStart, textLen),
                    lineMap.GetSpan(textStart, textLen)));
            }
            else
            {
                pos++;
            }
        }
    }

    private static void TokenizeTagInterior(
        string source,
        ref int pos,
        int end,
        SourceLineMap lineMap,
        List<WowToken> tokens)
    {
        while (pos < end)
        {
            while (pos < end && char.IsWhiteSpace(source[pos])) pos++;
            if (pos >= end) return;

            var c = source[pos];
            if (c == '>')
            {
                tokens.Add(new WowToken(WowTokenKind.TagClose, ">", lineMap.GetSpan(pos, 1)));
                pos++;
                return;
            }
            if (c == '/' && pos + 1 < end && source[pos + 1] == '>')
            {
                tokens.Add(new WowToken(WowTokenKind.TagSelfClose, "/>", lineMap.GetSpan(pos, 2)));
                pos += 2;
                return;
            }
            if (c == '=')
            {
                tokens.Add(new WowToken(WowTokenKind.Equals, "=", lineMap.GetSpan(pos, 1)));
                pos++;
                continue;
            }
            if (c == '"' || c == '\'')
            {
                var q = c;
                var sStart = pos++;
                while (pos < end && source[pos] != q)
                {
                    if (source[pos] == '\\' && pos + 1 < end) { pos += 2; continue; }
                    pos++;
                }
                if (pos < end && source[pos] == q) pos++;
                tokens.Add(new WowToken(
                    WowTokenKind.StringLiteral,
                    source.Substring(sStart, pos - sStart),
                    lineMap.GetSpan(sStart, pos - sStart)));
                continue;
            }
            if (c == '{')
            {
                var bStart = pos;
                if (!TrySkipBalancedBraces(source, ref pos, end))
                {
                    pos = FindLineEnd(source, bStart);
                    if (pos > end) pos = end;
                }
                tokens.Add(new WowToken(
                    WowTokenKind.BraceExpression,
                    source.Substring(bStart, pos - bStart),
                    lineMap.GetSpan(bStart, pos - bStart)));
                continue;
            }

            var idStart = pos;
            while (pos < end && !char.IsWhiteSpace(source[pos]) && source[pos] != '=' && source[pos] != '>' && source[pos] != '/')
            {
                pos++;
            }
            if (pos > idStart)
            {
                tokens.Add(new WowToken(
                    WowTokenKind.Identifier,
                    source.Substring(idStart, pos - idStart),
                    lineMap.GetSpan(idStart, pos - idStart)));
            }
            else
            {
                tokens.Add(new WowToken(WowTokenKind.Invalid, source.Substring(pos, 1), lineMap.GetSpan(pos, 1)));
                pos++;
            }
        }
    }

    internal static bool TrySkipBalancedParens(string source, ref int pos, int end)
    {
        if (pos >= end || source[pos] != '(') return false;
        var cursor = pos + 1;
        var depth = 1;

        while (cursor < end && depth > 0)
        {
            var c = source[cursor];
            if (c == '/' && cursor + 1 < end && source[cursor + 1] == '/')
            {
                cursor += 2;
                while (cursor < end && source[cursor] != '\r' && source[cursor] != '\n') cursor++;
                continue;
            }
            if (c == '/' && cursor + 1 < end && source[cursor + 1] == '*')
            {
                var closeComment = source.IndexOf("*/", cursor + 2, StringComparison.Ordinal);
                cursor = closeComment >= 0 && closeComment + 2 <= end ? closeComment + 2 : end;
                continue;
            }
            if (TrySkipCSharpStringLiteral(source, ref cursor, end))
            {
                continue;
            }
            if (c == '\'')
            {
                SkipCSharpCharLiteral(source, ref cursor, end);
                continue;
            }
            if (c == '(') depth++;
            else if (c == ')') depth--;
            cursor++;
        }

        if (depth == 0)
        {
            pos = cursor;
            return true;
        }
        return false;
    }

    internal static bool TryPeekControlKeyword(string source, int pos, int end, out string keyword, out int nextPos)
    {
        keyword = string.Empty;
        nextPos = pos;
        if (pos >= end || source[pos] != '@') return false;

        // Avoid matching emails or words like "foo@if"
        if (pos > 0 && IsIdentPart(source[pos - 1])) return false;

        var start = pos + 1;
        var cursor = start;
        while (cursor < end && IsAsciiLetter(source[cursor])) cursor++;
        if (cursor == start) return false;
        if (cursor < end && IsIdentPart(source[cursor])) return false;

        var word = source.Substring(start, cursor - start);
        if (word == "if" || word == "else" || word == "for" || word == "switch" || word == "case" || word == "default")
        {
            keyword = "@" + word;
            nextPos = cursor;
            return true;
        }

        return false;
    }

    internal static bool IsAsciiLetter(char c)
        => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');

    internal static bool IsIdentPart(char c)
        => IsAsciiLetter(c) || (c >= '0' && c <= '9') || c == '_';
}
