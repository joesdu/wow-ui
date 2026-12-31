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
        => Parse(filePath, source, externalFileResolver: null);

    /// <summary>
    /// Parses a <c>.wowui</c> component (legacy three-section or C+D <c>@component</c> syntax),
    /// optionally resolving external <c>.wowui</c>, <c>.css</c>, and <c>.less</c> imports via <paramref name="externalFileResolver"/>.
    /// </summary>
    public static WowUiDocument Parse(string filePath, string source, IWowUiExternalFileResolver? externalFileResolver)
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

        WowUiLexer.ScanTopLevel(source, lineMap, out var directives, out var sections, out var componentDecls, doc.Diagnostics);
        ParseDirectives(source, directives, lineMap, doc);

        WowSectionSlice? scriptSection = null;
        WowSectionSlice? templateSection = null;
        var styleSections = new List<WowSectionSlice>();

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
            else if (string.Equals(s.TagName, "style", StringComparison.OrdinalIgnoreCase))
            {
                styleSections.Add(s);
            }
        }

        if (componentDecls.Count > 0)
        {
            doc.SyntaxKind = WowComponentSyntaxKind.ComponentDeclaration;
            doc.StyleScoped = true;

            for (var i = 1; i < componentDecls.Count; i++)
            {
                doc.Diagnostics.Add(new WowDiagnostic(
                    "WOW028",
                    "Only one '@component' declaration is allowed per .wowui file.",
                    WowDiagnosticSeverity.Error,
                    componentDecls[i].KeywordSpan));
            }

            if (templateSection != null)
            {
                doc.Diagnostics.Add(new WowDiagnostic(
                    "WOW028",
                    "Cannot mix '@component' declaration with legacy '<template>' section in the same file.",
                    WowDiagnosticSeverity.Error,
                    templateSection.OpenTagSpan));
            }

            if (scriptSection != null)
            {
                doc.Diagnostics.Add(new WowDiagnostic(
                    "WOW028",
                    "Cannot mix '@component' declaration with legacy '<script>' section in the same file.",
                    WowDiagnosticSeverity.Error,
                    scriptSection.OpenTagSpan));
            }

            ParseComponentDeclaration(source, componentDecls[0], lineMap, doc);
        }
        else
        {
            doc.SyntaxKind = WowComponentSyntaxKind.LegacyThreeSection;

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
                WowUiCodeEmitter.ValidateInlineStyleBindings(doc.TemplateRootNodes, doc.Diagnostics);
            }
        }

        // Parse <style> header attributes first so StyleTokenType and StyleScoped apply to all style sources
        var hasExternalStyleImports = false;
        for (var i = 0; i < doc.Imports.Count; i++)
        {
            if (doc.Imports[i].Kind == WowImportKind.StyleFile)
            {
                hasExternalStyleImports = true;
                break;
            }
        }

        var inlineStyleHeaders = new List<(string Lang, bool Scoped, string TokenType)>(styleSections.Count);
        if (styleSections.Count > 0)
        {
            var firstStyle = styleSections[0];
            doc.StyleRaw = firstStyle.Content;
            doc.StyleStartLine = firstStyle.ContentSpan.StartLine;
            doc.StyleSpan = firstStyle.ContentSpan;

            ParseStyleSectionHeader(firstStyle, doc, out var firstLang);
            inlineStyleHeaders.Add((firstLang, doc.StyleScoped, doc.StyleTokenType ?? "AliasToken"));

            for (var i = 1; i < styleSections.Count; i++)
            {
                inlineStyleHeaders.Add(ParseSecondaryStyleHeader(styleSections[i], doc));
            }
        }
        else if (doc.SyntaxKind == WowComponentSyntaxKind.ComponentDeclaration || hasExternalStyleImports)
        {
            doc.StyleScoped = true;
            doc.StyleTokenType = "AliasToken";
        }

        // Create component-level shared LESS scope so sequential @import "*.less" and inline <style lang="less"> share variables/mixins
        var sharedLessScope = LessCompiler.CreateSharedScope();

        // Resolve external component imports (validation) and compile external style imports in declaration order
        ProcessExternalImports(filePath, doc, externalFileResolver, sharedLessScope);

        // Compile inline <style> block(s) last so inline rules override equal-specificity external rules
        for (var i = 0; i < styleSections.Count; i++)
        {
            var hdr = inlineStyleHeaders[i];
            CompileInlineStyleSection(
                source, filePath, styleSections[i], hdr.Lang, hdr.Scoped, hdr.TokenType,
                lineMap, doc, externalFileResolver, sharedLessScope);
        }

        return doc;
    }

    /// <summary>
    /// Extracts a lightweight component header summary (namespace, exported component name, parameters,
    /// generic type parameters, imports, usings, style metadata, and declared slots) without compiling CSS/LESS.
    /// </summary>
    public static WowUiComponentHeaderSummary ParseHeaderSummary(string filePath, string source)
    {
        source ??= string.Empty;
        filePath ??= string.Empty;

        var fallbackName = ExtractComponentName(filePath);
        var doc = new WowUiDocument(filePath, fallbackName)
        {
            SourceLength = source.Length
        };

        var declaredSlots = new List<string>();
        var hasDefaultSlot = false;

        if (!string.IsNullOrWhiteSpace(source))
        {
            var lineMap = new SourceLineMap(source);
            var scratchDiags = new List<WowDiagnostic>();
            WowUiLexer.ScanTopLevel(source, lineMap, out var directives, out var sections, out var componentDecls, scratchDiags);
            ParseDirectives(source, directives, lineMap, doc);

            WowSectionSlice? templateSection = null;
            WowSectionSlice? styleSection = null;
            for (var i = 0; i < sections.Count; i++)
            {
                var s = sections[i];
                if (string.Equals(s.TagName, "template", StringComparison.OrdinalIgnoreCase) && templateSection is null)
                {
                    templateSection = s;
                }
                else if (string.Equals(s.TagName, "style", StringComparison.OrdinalIgnoreCase) && styleSection is null)
                {
                    styleSection = s;
                }
            }

            if (componentDecls.Count > 0)
            {
                doc.SyntaxKind = WowComponentSyntaxKind.ComponentDeclaration;
                doc.StyleScoped = true;
                var comp = componentDecls[0];
                ParseComponentHeaderOnly(source, comp, lineMap, doc);
                if (comp.HasReturn && comp.TemplateStartOffset >= 0 && comp.TemplateEndOffset > comp.TemplateStartOffset)
                {
                    ScanDeclaredSlots(source, comp.TemplateStartOffset, comp.TemplateEndOffset, declaredSlots, ref hasDefaultSlot);
                }
            }
            else
            {
                doc.SyntaxKind = WowComponentSyntaxKind.LegacyThreeSection;
                if (templateSection != null)
                {
                    ScanDeclaredSlots(
                        source,
                        templateSection.ContentSpan.StartOffset,
                        templateSection.ContentSpan.EndOffset,
                        declaredSlots,
                        ref hasDefaultSlot);
                }
            }

            if (styleSection != null)
            {
                ParseStyleSectionHeader(styleSection, doc, out _);
            }
            else
            {
                doc.StyleTokenType = "AliasToken";
            }
        }

        return new WowUiComponentHeaderSummary(
            doc.FilePath,
            doc.Namespace,
            doc.ComponentName,
            doc.HasExplicitComponentName,
            doc.SyntaxKind,
            doc.HasHeaderErrors,
            doc.BaseType,
            doc.StyleKeyName,
            string.IsNullOrWhiteSpace(doc.StyleTokenType) ? "AliasToken" : doc.StyleTokenType!.Trim(),
            doc.StyleScoped,
            doc.TypeParams,
            doc.Params,
            doc.Imports,
            doc.UsingDirectives,
            declaredSlots,
            hasDefaultSlot);
    }

    private static string ExtractComponentName(string filePath)
    {
        var normalized = filePath.Replace('\\', '/');
        var slash = normalized.LastIndexOf('/');
        var fileName = slash >= 0 ? normalized[(slash + 1)..] : normalized;
        var dot = fileName.IndexOf('.');
        var raw = dot > 0 ? fileName[..dot] : fileName;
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
                var nsEnd = TrimTrailingSemicolonAndWhitespace(source, d.BodyOffset, d.BodyOffset + d.BodyLength);
                var ns = nsEnd > d.BodyOffset
                    ? source[d.BodyOffset..nsEnd].Trim()
                    : string.Empty;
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
                    doc.NamespaceSpan = lineMap.GetTrimmedSpan(source, d.BodyOffset, nsEnd - d.BodyOffset);
                }
            }
            else if (string.Equals(d.Keyword, "@using", StringComparison.Ordinal))
            {
                ParseUsingDirective(source, d, lineMap, doc);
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
                if (rawKey.Length >= 2 && rawKey[0] == '"' && rawKey[^1] == '"')
                {
                    rawKey = rawKey[1..^1];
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
            else if (string.Equals(d.Keyword, "@liveActivity", StringComparison.Ordinal))
            {
                ParseLiveActivityDirective(d, doc);
            }
        }
    }

    private static void ParseLiveActivityDirective(WowTopLevelDirectiveToken d, WowUiDocument doc)
    {
        var raw = d.Body.Trim().TrimEnd(';').Trim();
        var typeId = doc.ComponentName;
        string? appGroup = null;

        if (raw.Length > 0)
        {
            var pos = 0;
            while (pos < raw.Length)
            {
                while (pos < raw.Length && char.IsWhiteSpace(raw[pos])) pos++;
                if (pos >= raw.Length) break;

                if (raw[pos] == '"')
                {
                    var closeQuote = raw.IndexOf('"', pos + 1);
                    if (closeQuote < 0)
                    {
                        doc.Diagnostics.Add(new WowDiagnostic(
                            "WOW003",
                            "Unclosed string literal in @liveActivity directive.",
                            WowDiagnosticSeverity.Error,
                            d.Span));
                        return;
                    }
                    var val = raw.Substring(pos + 1, closeQuote - pos - 1).Trim();
                    if (val.Length > 0)
                    {
                        typeId = val;
                    }
                    pos = closeQuote + 1;
                }
                else
                {
                    var eq = raw.IndexOf('=', pos);
                    if (eq > pos)
                    {
                        var key = raw.Substring(pos, eq - pos).Trim();
                        pos = eq + 1;
                        while (pos < raw.Length && char.IsWhiteSpace(raw[pos])) pos++;
                        string val;
                        if (pos < raw.Length && raw[pos] == '"')
                        {
                            var closeQuote = raw.IndexOf('"', pos + 1);
                            if (closeQuote < 0)
                            {
                                doc.Diagnostics.Add(new WowDiagnostic(
                                    "WOW003",
                                    "Unclosed attribute value in @liveActivity directive.",
                                    WowDiagnosticSeverity.Error,
                                    d.Span));
                                return;
                            }
                            val = raw.Substring(pos + 1, closeQuote - pos - 1).Trim();
                            pos = closeQuote + 1;
                        }
                        else
                        {
                            var startVal = pos;
                            while (pos < raw.Length && !char.IsWhiteSpace(raw[pos])) pos++;
                            val = raw.Substring(startVal, pos - startVal);
                        }

                        if (string.Equals(key, "appGroup", StringComparison.OrdinalIgnoreCase))
                        {
                            appGroup = string.IsNullOrWhiteSpace(val) ? null : val;
                        }
                        else if (string.Equals(key, "id", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(val))
                        {
                            typeId = val;
                        }
                    }
                    else
                    {
                        var startIdent = pos;
                        while (pos < raw.Length && !char.IsWhiteSpace(raw[pos])) pos++;
                        var ident = raw.Substring(startIdent, pos - startIdent);
                        if (!string.IsNullOrWhiteSpace(ident))
                        {
                            typeId = ident;
                        }
                    }
                }
            }
        }

        doc.LiveActivity = new WowLiveActivityDirective(typeId, appGroup, d.Span);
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
            ? source[d.BodyOffset..bodyEnd].Trim()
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
            ? source[d.BodyOffset..bodyEnd].Trim()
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
            name = body[..wsIdx].Trim();
            var rest = body[(wsIdx + 1)..].Trim();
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

    private static int TrimTrailingSemicolonAndWhitespace(string source, int start, int end)
    {
        while (end > start && (source[end - 1] == ';' || char.IsWhiteSpace(source[end - 1])))
        {
            end--;
        }
        return end;
    }

    private static void ParseUsingDirective(
        string source,
        WowTopLevelDirectiveToken d,
        SourceLineMap lineMap,
        WowUiDocument doc)
    {
        var bodyEnd = TrimTrailingSemicolonAndWhitespace(source, d.BodyOffset, d.BodyOffset + d.BodyLength);
        var rawSpan = lineMap.GetTrimmedSpan(source, d.BodyOffset, bodyEnd - d.BodyOffset);
        var rawText = rawSpan.IsEmpty ? string.Empty : source.Substring(rawSpan.StartOffset, rawSpan.Length);
        if (rawText.Length == 0)
        {
            doc.Diagnostics.Add(new WowDiagnostic(
                "WOW003",
                "Invalid @using directive: expected a C# namespace or alias.",
                WowDiagnosticSeverity.Error,
                d.Span));
            return;
        }

        doc.Usings.Add(rawText);

        var isStatic = false;
        var contentStart = rawSpan.StartOffset;
        var contentEnd = rawSpan.EndOffset;
        if (rawText.StartsWith("static", StringComparison.Ordinal) &&
            rawText.Length > 6 &&
            char.IsWhiteSpace(rawText[6]))
        {
            isStatic = true;
            contentStart += 6;
            while (contentStart < contentEnd && char.IsWhiteSpace(source[contentStart])) contentStart++;
        }

        var contentText = contentEnd > contentStart
            ? source[contentStart..contentEnd]
            : string.Empty;
        var eqRel = !isStatic ? FindTopLevelEquals(contentText) : -1;
        if (eqRel > 0)
        {
            var aliasSpan = lineMap.GetTrimmedSpan(source, contentStart, eqRel);
            var alias = source.Substring(aliasSpan.StartOffset, aliasSpan.Length);
            var targetSpan = lineMap.GetTrimmedSpan(source, contentStart + eqRel + 1, contentEnd - (contentStart + eqRel + 1));
            var target = source.Substring(targetSpan.StartOffset, targetSpan.Length);

            doc.UsingDirectives.Add(new WowUsingDirective(
                rawText,
                alias,
                target,
                isAlias: true,
                isStatic: false,
                d.Span.StartLine,
                d.Span,
                aliasSpan,
                targetSpan));
        }
        else
        {
            var targetSpan = lineMap.GetTrimmedSpan(source, contentStart, contentEnd - contentStart);
            var target = targetSpan.IsEmpty ? string.Empty : source.Substring(targetSpan.StartOffset, targetSpan.Length);
            doc.UsingDirectives.Add(new WowUsingDirective(
                rawText,
                alias: null,
                target,
                isAlias: false,
                isStatic: isStatic,
                d.Span.StartLine,
                d.Span,
                WowSourceSpan.Empty,
                targetSpan));
        }
    }

    private static void ParseImportDirective(
        string source,
        WowTopLevelDirectiveToken d,
        SourceLineMap lineMap,
        WowUiDocument doc)
    {
        var bodyEnd = TrimTrailingSemicolonAndWhitespace(source, d.BodyOffset, d.BodyOffset + d.BodyLength);
        var trimmedBodySpan = lineMap.GetTrimmedSpan(source, d.BodyOffset, bodyEnd - d.BodyOffset);
        var body = trimmedBodySpan.IsEmpty
            ? string.Empty
            : source.Substring(trimmedBodySpan.StartOffset, trimmedBodySpan.Length);

        if (body.Length == 0)
        {
            doc.Diagnostics.Add(new WowDiagnostic(
                "WOW003",
                "Invalid @import directive. Expected '@import \"./Component.wowui\";', '@import \"./styles.less\";', '@import Namespace', or '@import Alias = Namespace.Type'.",
                WowDiagnosticSeverity.Error,
                d.Span));
            return;
        }

        var eq = FindTopLevelEquals(body);
        string? alias = null;
        var aliasSpan = WowSourceSpan.Empty;
        int rhsAbsStart;
        int rhsAbsEnd;

        if (eq >= 0)
        {
            aliasSpan = lineMap.GetTrimmedSpan(source, trimmedBodySpan.StartOffset, eq);
            alias = aliasSpan.IsEmpty ? string.Empty : source.Substring(aliasSpan.StartOffset, aliasSpan.Length);
            rhsAbsStart = trimmedBodySpan.StartOffset + eq + 1;
            rhsAbsEnd = trimmedBodySpan.EndOffset;
        }
        else
        {
            rhsAbsStart = trimmedBodySpan.StartOffset;
            rhsAbsEnd = trimmedBodySpan.EndOffset;
        }

        var rhsSpan = lineMap.GetTrimmedSpan(source, rhsAbsStart, rhsAbsEnd - rhsAbsStart);
        var rhs = rhsSpan.IsEmpty ? string.Empty : source.Substring(rhsSpan.StartOffset, rhsSpan.Length);

        // Quoted file path import: @import "./Component.wowui"; / @import Alias = "./Card.wowui"; / @import "./index.less";
        if (rhs.Length > 0 && (rhs[0] == '"' || rhs[0] == '\''))
        {
            var quote = rhs[0];
            if (rhs.Length < 2 || rhs[^1] != quote)
            {
                doc.Diagnostics.Add(new WowDiagnostic(
                    "WOW003",
                    $"Unterminated path literal in @import directive: '@import {body}'.",
                    WowDiagnosticSeverity.Error,
                    d.Span));
                return;
            }

            if (alias != null && !IsValidSimpleIdentifier(alias))
            {
                doc.Diagnostics.Add(new WowDiagnostic(
                    "WOW003",
                    $"Invalid @import alias '{alias}'. Expected a valid C# identifier.",
                    WowDiagnosticSeverity.Error,
                    aliasSpan.IsEmpty ? d.Span : aliasSpan));
                return;
            }

            var rawPath = rhs[1..^1];
            var pathSpan = lineMap.GetSpan(rhsSpan.StartOffset + 1, Math.Max(0, rhsSpan.Length - 2));

            if (WowUiPathResolver.IsRemoteOrSchemeUri(rawPath))
            {
                doc.Diagnostics.Add(new WowDiagnostic(
                    "WOW022",
                    $"Remote or URI-scheme @import '{rawPath}' is not supported. Use a project-relative file path.",
                    WowDiagnosticSeverity.Error,
                    pathSpan.IsEmpty ? d.Span : pathSpan));
                doc.Imports.Add(new WowImportDirective(
                    alias,
                    rawPath,
                    d.Span.StartLine,
                    d.Span,
                    pathSpan,
                    WowImportKind.UnsupportedFile,
                    styleLang: null,
                    aliasSpan: aliasSpan));
                return;
            }

            if (WowUiPathResolver.IsRootedOrAbsolutePath(rawPath))
            {
                doc.Diagnostics.Add(new WowDiagnostic(
                    "WOW022",
                    $"Absolute or rooted @import path '{rawPath}' is not supported. Use a project-relative path starting with './' or '../'.",
                    WowDiagnosticSeverity.Error,
                    pathSpan.IsEmpty ? d.Span : pathSpan));
                doc.Imports.Add(new WowImportDirective(
                    alias,
                    rawPath,
                    d.Span.StartLine,
                    d.Span,
                    pathSpan,
                    WowImportKind.UnsupportedFile,
                    styleLang: null,
                    aliasSpan: aliasSpan));
                return;
            }

            if (rawPath.EndsWith(".wowui", StringComparison.OrdinalIgnoreCase))
            {
                doc.Imports.Add(new WowImportDirective(
                    alias,
                    rawPath,
                    d.Span.StartLine,
                    d.Span,
                    pathSpan,
                    WowImportKind.ComponentFile,
                    styleLang: null,
                    aliasSpan: aliasSpan));
                return;
            }

            if (rawPath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            {
                doc.Imports.Add(new WowImportDirective(
                    alias,
                    rawPath,
                    d.Span.StartLine,
                    d.Span,
                    pathSpan,
                    WowImportKind.SvgFile,
                    styleLang: null,
                    aliasSpan: aliasSpan));
                return;
            }

            if (rawPath.EndsWith(".css", StringComparison.OrdinalIgnoreCase) ||
                rawPath.EndsWith(".less", StringComparison.OrdinalIgnoreCase))
            {
                if (alias != null)
                {
                    doc.Diagnostics.Add(new WowDiagnostic(
                        "WOW025",
                        $"Aliases are not supported on stylesheet @import '{rawPath}'. Remove the alias '{alias} ='.",
                        WowDiagnosticSeverity.Error,
                        d.Span));
                    doc.Imports.Add(new WowImportDirective(
                        alias,
                        rawPath,
                        d.Span.StartLine,
                        d.Span,
                        pathSpan,
                        WowImportKind.UnsupportedFile,
                        styleLang: null,
                        aliasSpan: aliasSpan));
                    return;
                }

                var styleLang = rawPath.EndsWith(".less", StringComparison.OrdinalIgnoreCase) ? "less" : "css";
                doc.Imports.Add(new WowImportDirective(
                    alias: null,
                    rawPath,
                    d.Span.StartLine,
                    d.Span,
                    pathSpan,
                    WowImportKind.StyleFile,
                    styleLang: styleLang,
                    aliasSpan: WowSourceSpan.Empty));
                return;
            }

            doc.Diagnostics.Add(new WowDiagnostic(
                "WOW025",
                $"Unsupported @import file type '{rawPath}'. Only '.wowui', '.svg', '.css', and '.less' files can be imported; reference C# types with '@using'.",
                WowDiagnosticSeverity.Error,
                pathSpan.IsEmpty ? d.Span : pathSpan));
            doc.Imports.Add(new WowImportDirective(
                alias,
                rawPath,
                d.Span.StartLine,
                d.Span,
                pathSpan,
                WowImportKind.UnsupportedFile,
                styleLang: null,
                aliasSpan: aliasSpan));
            return;
        }

        // Legacy unquoted namespace or type alias import
        if (eq >= 0)
        {
            if (string.IsNullOrEmpty(alias) || !IsValidSimpleIdentifier(alias!) || !IsValidTypeExpression(rhs))
            {
                doc.Diagnostics.Add(new WowDiagnostic(
                    "WOW003",
                    $"Invalid @import alias syntax: '@import {body}'. Expected '@import Alias = Namespace.Type'.",
                    WowDiagnosticSeverity.Error,
                    d.Span));
                return;
            }

            doc.Imports.Add(new WowImportDirective(
                alias,
                rhs,
                d.Span.StartLine,
                d.Span,
                rhsSpan.IsEmpty ? d.Span : rhsSpan,
                WowImportKind.NamespaceOrType,
                styleLang: null,
                aliasSpan: aliasSpan));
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

            doc.Imports.Add(new WowImportDirective(
                null,
                body,
                d.Span.StartLine,
                d.Span,
                trimmedBodySpan,
                WowImportKind.NamespaceOrType,
                styleLang: null,
                aliasSpan: WowSourceSpan.Empty));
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
            ? source[bodyOffset..bodyEnd]
            : string.Empty;

        string? defaultExpr = null;
        var defaultSpan = WowSourceSpan.Empty;
        var eq = FindTopLevelEquals(bodyRaw);
        int declAbsStart = bodyOffset;
        int declAbsEnd = bodyEnd;

        if (eq > 0)
        {
            var exprAbsStart = bodyOffset + eq + 1;
            var exprRawLen = bodyEnd - exprAbsStart;
            defaultSpan = lineMap.GetTrimmedSpan(source, exprAbsStart, exprRawLen);
            defaultExpr = source.Substring(defaultSpan.StartOffset, defaultSpan.Length);
            declAbsEnd = bodyOffset + eq;
        }

        if (TrySplitTypeAndNameWithSpans(source, declAbsStart, declAbsEnd, lineMap, out var typeName, out var typeSpan, out var propName, out var nameSpan))
        {
            doc.Params.Add(new WowParamDirective(typeName, propName, defaultExpr, d.Span.StartLine, defaultSpan, d.Span, nameSpan, typeSpan));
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
        var brace = 0;
        var i = 0;
        var len = text.Length;
        while (i < len)
        {
            var c = text[i];
            if (WowUiLexer.TrySkipCSharpStringLiteral(text, ref i, len)) continue;
            if (c == '\'') { WowUiLexer.SkipCSharpCharLiteral(text, ref i, len); continue; }
            if (c == '<') angle++;
            else if (c == '>' && angle > 0) angle--;
            else if (c == '(') paren++;
            else if (c == ')' && paren > 0) paren--;
            else if (c == '[') bracket++;
            else if (c == ']' && bracket > 0) bracket--;
            else if (c == '{') brace++;
            else if (c == '}' && brace > 0) brace--;
            else if (c == '=' && angle == 0 && paren == 0 && bracket == 0 && brace == 0)
            {
                var prev = i > 0 ? text[i - 1] : '\0';
                var next = i + 1 < len ? text[i + 1] : '\0';
                if (prev != '=' && prev != '!' && prev != '<' && prev != '>' && next != '=' && next != '>')
                {
                    return i;
                }
            }
            i++;
        }
        return -1;
    }

    private static bool TrySplitTypeAndNameWithSpans(
        string source,
        int absStart,
        int absEnd,
        SourceLineMap lineMap,
        out string typeName,
        out WowSourceSpan typeSpan,
        out string propName,
        out WowSourceSpan nameSpan)
    {
        typeName = string.Empty;
        typeSpan = WowSourceSpan.Empty;
        propName = string.Empty;
        nameSpan = WowSourceSpan.Empty;

        var trimmedSpan = lineMap.GetTrimmedSpan(source, absStart, Math.Max(0, absEnd - absStart));
        if (trimmedSpan.IsEmpty) return false;

        var declPart = source.Substring(trimmedSpan.StartOffset, trimmedSpan.Length);
        var lastSpace = FindLastTopLevelWhitespace(declPart);
        if (lastSpace <= 0) return false;

        typeSpan = lineMap.GetTrimmedSpan(source, trimmedSpan.StartOffset, lastSpace);
        nameSpan = lineMap.GetTrimmedSpan(source, trimmedSpan.StartOffset + lastSpace + 1, trimmedSpan.Length - lastSpace - 1);
        if (typeSpan.IsEmpty || nameSpan.IsEmpty) return false;

        typeName = source.Substring(typeSpan.StartOffset, typeSpan.Length);
        propName = source.Substring(nameSpan.StartOffset, nameSpan.Length);
        return typeName.Length > 0 && IsValidSimpleIdentifier(propName);
    }

    private static bool TrySplitTypeAndName(string declPart, out string typeName, out string propName)
    {
        typeName = string.Empty;
        propName = string.Empty;
        if (string.IsNullOrWhiteSpace(declPart)) return false;

        var lastSpace = FindLastTopLevelWhitespace(declPart);
        if (lastSpace <= 0) return false;
        typeName = declPart[..lastSpace].Trim();
        propName = declPart[(lastSpace + 1)..].Trim();
        return typeName.Length > 0 && IsValidSimpleIdentifier(propName);
    }

    private static int FindLastTopLevelWhitespace(string declPart)
    {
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
        return lastSpace;
    }

    // =========================================================================
    // 1B. C+D @component Declaration Parser & Top-Level Statement Validation
    // =========================================================================

    private static void ParseComponentDeclaration(
        string source,
        WowComponentSlice slice,
        SourceLineMap lineMap,
        WowUiDocument doc)
    {
        ParseComponentHeaderOnly(source, slice, lineMap, doc);

        if (!slice.HasBody)
        {
            doc.HasHeaderErrors = true;
            doc.Diagnostics.Add(new WowDiagnostic(
                "WOW028",
                $"Expected '{{' to open '@component {doc.ComponentName}' body.",
                WowDiagnosticSeverity.Error,
                slice.HeaderSpan));
            return;
        }

        if (!slice.HasCloseBrace)
        {
            doc.Diagnostics.Add(new WowDiagnostic(
                "WOW028",
                $"Unclosed '@component {doc.ComponentName}' block; expected '}}'.",
                WowDiagnosticSeverity.Error,
                slice.KeywordSpan));
        }

        // Extract C# member block before top-level 'return'
        var rawScriptStart = slice.BodyOpenBraceOffset + 1;
        var rawScriptEnd = slice.HasReturn
            ? slice.ReturnKeywordOffset
            : (slice.HasCloseBrace ? slice.BodyCloseBraceOffset : slice.BodySpan.EndOffset);

        if (rawScriptEnd > rawScriptStart)
        {
            SliceComponentScript(source, rawScriptStart, rawScriptEnd, lineMap, doc);
            if (!string.IsNullOrWhiteSpace(doc.ScriptCode))
            {
                ValidateComponentMemberRegion(source, doc.ScriptSpan.StartOffset, doc.ScriptSpan.EndOffset, lineMap, doc.Diagnostics);
            }
        }

        if (!slice.HasReturn)
        {
            doc.Diagnostics.Add(new WowDiagnostic(
                "WOW028",
                $"Missing 'return (...)' view expression inside '@component {doc.ComponentName}'.",
                WowDiagnosticSeverity.Error,
                slice.KeywordSpan));
            return;
        }

        if (slice.TemplateStartOffset < 0)
        {
            doc.Diagnostics.Add(new WowDiagnostic(
                "WOW028",
                "Invalid 'return' statement inside '@component'. Expected 'return (<Root>...</Root>);'.",
                WowDiagnosticSeverity.Error,
                lineMap.GetSpan(slice.ReturnKeywordOffset, 6)));
            return;
        }

        var returnEnd = slice.ReturnEndOffset > slice.ReturnKeywordOffset
            ? slice.ReturnEndOffset
            : Math.Max(slice.ReturnKeywordOffset + 6, slice.TemplateEndOffset);
        doc.ReturnSpan = lineMap.GetSpan(slice.ReturnKeywordOffset, returnEnd - slice.ReturnKeywordOffset);

        if (slice.ReturnParenUnclosed)
        {
            doc.Diagnostics.Add(new WowDiagnostic(
                "WOW028",
                "Unclosed 'return (...)' view expression in '@component'; expected ')'.",
                WowDiagnosticSeverity.Error,
                lineMap.GetSpan(slice.ReturnKeywordOffset, 6)));
        }

        var templateLen = Math.Max(0, slice.TemplateEndOffset - slice.TemplateStartOffset);
        doc.TemplateRaw = source.Substring(slice.TemplateStartOffset, templateLen);
        doc.TemplateSpan = lineMap.GetSpan(slice.TemplateStartOffset, templateLen);
        doc.TemplateStartLine = doc.TemplateSpan.StartLine;

        var templateParser = new TemplateRecursiveParser(
            source,
            slice.TemplateStartOffset,
            slice.TemplateEndOffset,
            lineMap,
            doc.Diagnostics);

        var rootNodes = templateParser.ParseRoot(stopOnCloseParen: slice.ReturnHasParens);
        WowTemplateNode? firstNonElementRoot = null;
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
                        "WOW028",
                        "'@component' return view must have a single root element; multiple root elements are not supported.",
                        WowDiagnosticSeverity.Error,
                        elem.TagSpan));
                }
            }
            else firstNonElementRoot ??= node;
        }
        WowUiCodeEmitter.ValidateInlineStyleBindings(doc.TemplateRootNodes, doc.Diagnostics);

        if (doc.TemplateRoot is null)
        {
            doc.Diagnostics.Add(new WowDiagnostic(
                "WOW028",
                "'@component' return view must return a single root element.",
                WowDiagnosticSeverity.Error,
                firstNonElementRoot != null && !firstNonElementRoot.Span.IsEmpty ? firstNonElementRoot.Span : doc.ReturnSpan));
        }
        else if (firstNonElementRoot != null)
        {
            doc.Diagnostics.Add(new WowDiagnostic(
                "WOW028",
                "'@component' return view must have a single root element without sibling top-level nodes.",
                WowDiagnosticSeverity.Error,
                firstNonElementRoot.Span.IsEmpty ? doc.ReturnSpan : firstNonElementRoot.Span));
        }

        if (slice.TrailingCodeStartOffset >= 0 && slice.TrailingCodeEndOffset > slice.TrailingCodeStartOffset)
        {
            var trailSpan = lineMap.GetTrimmedSpan(
                source,
                slice.TrailingCodeStartOffset,
                slice.TrailingCodeEndOffset - slice.TrailingCodeStartOffset);
            if (!trailSpan.IsEmpty)
            {
                doc.Diagnostics.Add(new WowDiagnostic(
                    "WOW028",
                    "Unexpected code after 'return (...)' inside '@component'. The view return must be the final item in the component body.",
                    WowDiagnosticSeverity.Error,
                    trailSpan));
            }
        }
    }

    private static void ParseComponentHeaderOnly(
        string source,
        WowComponentSlice slice,
        SourceLineMap lineMap,
        WowUiDocument doc)
    {
        doc.ComponentHeaderSpan = slice.HeaderSpan;
        doc.ComponentBodySpan = slice.BodySpan;

        var pos = slice.HeaderBodyStartOffset;
        var end = slice.HeaderBodyEndOffset;
        WowUiLexer.SkipCSharpWhitespaceAndComments(source, ref pos, end);

        // 1. Exported component name
        var nameStart = pos;
        while (pos < end && (char.IsLetterOrDigit(source[pos]) || source[pos] == '_')) pos++;
        var name = pos > nameStart ? source[nameStart..pos] : string.Empty;

        if (name.Length == 0 || !IsValidSimpleIdentifier(name))
        {
            doc.HasHeaderErrors = true;
            var errSpan = pos > nameStart ? lineMap.GetSpan(nameStart, pos - nameStart) : slice.KeywordSpan;
            doc.Diagnostics.Add(new WowDiagnostic(
                "WOW028",
                "Expected a valid component identifier after '@component'.",
                WowDiagnosticSeverity.Error,
                errSpan));
        }
        else
        {
            doc.ComponentName = name;
            doc.HasExplicitComponentName = true;
            doc.ComponentNameSpan = lineMap.GetSpan(nameStart, pos - nameStart);
        }

        WowUiLexer.SkipCSharpWhitespaceAndComments(source, ref pos, end);

        // 2. Optional generic type parameter list <T1, T2>
        var inlineTypeParams = new List<(string Name, WowSourceSpan Span, string? Constraint)>();
        if (pos < end && source[pos] == '<')
        {
            var angleStart = pos;
            var angleClose = FindMatchingDelimiterInCSharp(source, pos, end, '<', '>');
            if (angleClose < 0)
            {
                doc.HasHeaderErrors = true;
                doc.Diagnostics.Add(new WowDiagnostic(
                    "WOW028",
                    "Unclosed generic type parameter list '<...>' on '@component'.",
                    WowDiagnosticSeverity.Error,
                    lineMap.GetSpan(angleStart, Math.Max(1, end - angleStart))));
                pos = end;
            }
            else
            {
                var tpRanges = SplitCSharpTopLevelCommaRanges(source, angleStart + 1, angleClose);
                for (var i = 0; i < tpRanges.Count; i++)
                {
                    var tpSpan = TrimCSharpSpan(source, tpRanges[i].Start, tpRanges[i].End, lineMap);
                    if (tpSpan.IsEmpty) continue;
                    var tpName = source.Substring(tpSpan.StartOffset, tpSpan.Length);
                    if (!IsValidSimpleIdentifier(tpName))
                    {
                        doc.HasHeaderErrors = true;
                        doc.Diagnostics.Add(new WowDiagnostic(
                            "WOW028",
                            $"Invalid generic type parameter '{tpName}' on '@component'.",
                            WowDiagnosticSeverity.Error,
                            tpSpan));
                        continue;
                    }
                    inlineTypeParams.Add((tpName, tpSpan, null));
                }
                pos = angleClose + 1;
            }
        }

        WowUiLexer.SkipCSharpWhitespaceAndComments(source, ref pos, end);

        // 3. Optional parameter list (Type Name = default, ...)
        if (pos < end && source[pos] == '(')
        {
            var parenStart = pos;
            var parenClose = FindMatchingDelimiterInCSharp(source, pos, end, '(', ')');
            int paramListEnd;
            if (parenClose < 0)
            {
                doc.HasHeaderErrors = true;
                doc.Diagnostics.Add(new WowDiagnostic(
                    "WOW028",
                    "Unclosed parameter list '(...)' on '@component'.",
                    WowDiagnosticSeverity.Error,
                    lineMap.GetSpan(parenStart, Math.Max(1, end - parenStart))));
                paramListEnd = end;
                pos = end;
            }
            else
            {
                paramListEnd = parenClose;
                pos = parenClose + 1;
            }

            ParseComponentParameterList(source, parenStart + 1, paramListEnd, lineMap, doc);
        }

        WowUiLexer.SkipCSharpWhitespaceAndComments(source, ref pos, end);

        // 4. Optional 'where T : ...' generic constraint clauses
        if (pos < end)
        {
            ParseComponentWhereClauses(source, pos, end, lineMap, inlineTypeParams, doc);
        }

        for (var i = 0; i < inlineTypeParams.Count; i++)
        {
            var tp = inlineTypeParams[i];
            doc.TypeParams.Add(new WowTypeParamDirective(tp.Name, tp.Constraint, tp.Span.StartLine, tp.Span));
        }
    }

    private static void ParseComponentParameterList(
        string source,
        int start,
        int end,
        SourceLineMap lineMap,
        WowUiDocument doc)
    {
        var ranges = SplitCSharpTopLevelCommaRanges(source, start, end);
        for (var i = 0; i < ranges.Count; i++)
        {
            var paramSpan = TrimCSharpSpan(source, ranges[i].Start, ranges[i].End, lineMap);
            if (paramSpan.IsEmpty) continue;

            var paramRaw = source.Substring(paramSpan.StartOffset, paramSpan.Length);
            var eq = FindTopLevelEquals(paramRaw);

            string? defaultExpr = null;
            var defaultSpan = WowSourceSpan.Empty;
            var declAbsStart = paramSpan.StartOffset;
            var declAbsEnd = paramSpan.EndOffset;

            if (eq > 0)
            {
                defaultSpan = TrimCSharpSpan(source, paramSpan.StartOffset + eq + 1, paramSpan.EndOffset, lineMap);
                if (defaultSpan.IsEmpty)
                {
                    doc.HasHeaderErrors = true;
                    doc.Diagnostics.Add(new WowDiagnostic(
                        "WOW028",
                        "Missing default value expression after '=' in '@component' parameter.",
                        WowDiagnosticSeverity.Error,
                        paramSpan));
                }
                else
                {
                    defaultExpr = source.Substring(defaultSpan.StartOffset, defaultSpan.Length);
                }
                declAbsEnd = paramSpan.StartOffset + eq;
            }

            if (TrySplitTypeAndNameWithSpans(
                source,
                declAbsStart,
                declAbsEnd,
                lineMap,
                out var typeName,
                out var typeSpan,
                out var propName,
                out var nameSpan))
            {
                doc.Params.Add(new WowParamDirective(
                    typeName,
                    propName,
                    defaultExpr,
                    paramSpan.StartLine,
                    defaultSpan,
                    paramSpan,
                    nameSpan,
                    typeSpan));
            }
            else
            {
                doc.HasHeaderErrors = true;
                doc.Diagnostics.Add(new WowDiagnostic(
                    "WOW028",
                    $"Invalid parameter declaration '{paramRaw}' in '@component'. Expected 'Type Name [= default]'.",
                    WowDiagnosticSeverity.Error,
                    paramSpan));
            }
        }
    }

    private static void ParseComponentWhereClauses(
        string source,
        int start,
        int end,
        SourceLineMap lineMap,
        List<(string Name, WowSourceSpan Span, string? Constraint)> inlineTypeParams,
        WowUiDocument doc)
    {
        var wherePositions = new List<int>();
        var pos = start;
        var angle = 0;
        var paren = 0;
        var bracket = 0;

        while (pos < end)
        {
            WowUiLexer.SkipCSharpWhitespaceAndComments(source, ref pos, end);
            if (pos >= end) break;

            var c = source[pos];
            if (WowUiLexer.TrySkipCSharpStringLiteral(source, ref pos, end)) continue;
            if (c == '\'') { WowUiLexer.SkipCSharpCharLiteral(source, ref pos, end); continue; }
            if (c == '<') { angle++; pos++; continue; }
            if (c == '>' && angle > 0) { angle--; pos++; continue; }
            if (c == '(') { paren++; pos++; continue; }
            if (c == ')' && paren > 0) { paren--; pos++; continue; }
            if (c == '[') { bracket++; pos++; continue; }
            if (c == ']' && bracket > 0) { bracket--; pos++; continue; }

            if (angle == 0 && paren == 0 && bracket == 0 &&
                pos + 5 <= end &&
                string.Compare(source, pos, "where", 0, 5, StringComparison.Ordinal) == 0 &&
                (pos == start || !WowUiLexer.IsIdentPart(source[pos - 1])) &&
                (pos + 5 == end || !WowUiLexer.IsIdentPart(source[pos + 5])))
            {
                wherePositions.Add(pos);
                pos += 5;
                continue;
            }

            if (wherePositions.Count == 0)
            {
                doc.HasHeaderErrors = true;
                var badSpan = TrimCSharpSpan(source, pos, end, lineMap);
                doc.Diagnostics.Add(new WowDiagnostic(
                    "WOW028",
                    $"Unexpected token in '@component' header: '{source.Substring(badSpan.StartOffset, badSpan.Length)}'.",
                    WowDiagnosticSeverity.Error,
                    badSpan));
                return;
            }

            pos++;
        }

        for (var i = 0; i < wherePositions.Count; i++)
        {
            var clauseStart = wherePositions[i];
            var clauseEnd = i + 1 < wherePositions.Count ? wherePositions[i + 1] : end;
            var clauseSpan = TrimCSharpSpan(source, clauseStart, clauseEnd, lineMap);
            if (clauseSpan.IsEmpty) continue;

            var clauseText = source.Substring(clauseSpan.StartOffset, clauseSpan.Length);
            var afterWhere = clauseSpan.StartOffset + 5;
            WowUiLexer.SkipCSharpWhitespaceAndComments(source, ref afterWhere, clauseSpan.EndOffset);
            var targetStart = afterWhere;
            while (afterWhere < clauseSpan.EndOffset && WowUiLexer.IsIdentPart(source[afterWhere])) afterWhere++;
            var targetName = afterWhere > targetStart ? source[targetStart..afterWhere] : string.Empty;

            var matched = false;
            for (var t = 0; t < inlineTypeParams.Count; t++)
            {
                if (string.Equals(inlineTypeParams[t].Name, targetName, StringComparison.Ordinal))
                {
                    var existing = inlineTypeParams[t].Constraint;
                    var combined = string.IsNullOrEmpty(existing) ? clauseText : existing + " " + clauseText;
                    inlineTypeParams[t] = (inlineTypeParams[t].Name, inlineTypeParams[t].Span, combined);
                    matched = true;
                    break;
                }
            }

            if (!matched)
            {
                doc.HasHeaderErrors = true;
                doc.Diagnostics.Add(new WowDiagnostic(
                    "WOW028",
                    $"Generic constraint '{clauseText}' does not match any type parameter on '@component {doc.ComponentName}'.",
                    WowDiagnosticSeverity.Error,
                    clauseSpan));
            }
        }
    }

    private static void SliceComponentScript(
        string source,
        int rawStart,
        int rawEnd,
        SourceLineMap lineMap,
        WowUiDocument doc)
    {
        var sStart = rawStart;
        var sEnd = rawEnd;

        // Skip leading blank lines while keeping indentation of the first non-blank line intact
        while (sStart < sEnd)
        {
            var probe = sStart;
            while (probe < sEnd && (source[probe] == ' ' || source[probe] == '\t')) probe++;
            if (probe < sEnd && source[probe] == '\r')
            {
                probe++;
                if (probe < sEnd && source[probe] == '\n') probe++;
                sStart = probe;
                continue;
            }
            if (probe < sEnd && source[probe] == '\n')
            {
                sStart = probe + 1;
                continue;
            }
            break;
        }

        // Trim trailing whitespace and blank lines before 'return'
        while (sEnd > sStart && char.IsWhiteSpace(source[sEnd - 1]))
        {
            sEnd--;
        }

        if (sEnd <= sStart) return;

        doc.ScriptCode = source[sStart..sEnd];
        doc.ScriptSpan = lineMap.GetSpan(sStart, sEnd - sStart);
        doc.ScriptStartLine = doc.ScriptSpan.StartLine;
    }

    private static void ValidateComponentMemberRegion(
        string source,
        int start,
        int end,
        SourceLineMap lineMap,
        List<WowDiagnostic> diagnostics)
    {
        var pos = start;
        var braceDepth = 0;
        var parenDepth = 0;
        var bracketDepth = 0;
        var atStatementStart = true;

        while (pos < end)
        {
            if (char.IsWhiteSpace(source[pos])) { pos++; continue; }

            var c = source[pos];
            if (c == '/' && pos + 1 < end && source[pos + 1] == '/')
            {
                pos += 2;
                while (pos < end && source[pos] != '\r' && source[pos] != '\n') pos++;
                continue;
            }
            if (c == '/' && pos + 1 < end && source[pos + 1] == '*')
            {
                var close = source.IndexOf("*/", pos + 2, StringComparison.Ordinal);
                pos = close >= 0 && close + 2 <= end ? close + 2 : end;
                continue;
            }
            if (c == '#' && WowUiLexer.IsLineStart(source, pos))
            {
                while (pos < end && source[pos] != '\r' && source[pos] != '\n') pos++;
                continue;
            }
            if (WowUiLexer.TrySkipCSharpStringLiteral(source, ref pos, end))
            {
                if (braceDepth == 0 && parenDepth == 0 && bracketDepth == 0) atStatementStart = false;
                continue;
            }
            if (c == '\'')
            {
                WowUiLexer.SkipCSharpCharLiteral(source, ref pos, end);
                if (braceDepth == 0 && parenDepth == 0 && bracketDepth == 0) atStatementStart = false;
                continue;
            }

            // Attributes like [ObservableProperty] at member start do not leave statement-start state
            if (c == '[' && braceDepth == 0 && parenDepth == 0 && bracketDepth == 0 && atStatementStart)
            {
                var closeBracket = FindMatchingDelimiterInCSharp(source, pos, end, '[', ']');
                pos = closeBracket >= 0 ? closeBracket + 1 : end;
                continue;
            }

            if (c == '{') { braceDepth++; atStatementStart = false; pos++; continue; }
            if (c == '}')
            {
                if (braceDepth > 0) braceDepth--;
                if (braceDepth == 0 && parenDepth == 0 && bracketDepth == 0) atStatementStart = true;
                pos++;
                continue;
            }
            if (c == '(') { parenDepth++; if (braceDepth == 0) atStatementStart = false; pos++; continue; }
            if (c == ')') { if (parenDepth > 0) parenDepth--; pos++; continue; }
            if (c == '[') { bracketDepth++; if (braceDepth == 0) atStatementStart = false; pos++; continue; }
            if (c == ']') { if (bracketDepth > 0) bracketDepth--; pos++; continue; }
            if (c == ';' && braceDepth == 0 && parenDepth == 0 && bracketDepth == 0)
            {
                atStatementStart = true;
                pos++;
                continue;
            }

            if (braceDepth == 0 && parenDepth == 0 && bracketDepth == 0 && atStatementStart &&
                (WowUiLexer.IsAsciiLetter(c) || c == '_'))
            {
                var wordStart = pos++;
                while (pos < end && WowUiLexer.IsIdentPart(source[pos])) pos++;
                var word = source[wordStart..pos];

                if (IsDisallowedTopLevelStatementKeyword(word))
                {
                    diagnostics.Add(new WowDiagnostic(
                        "WOW028",
                        $"Top-level '{word}' statement is not allowed inside '@component'. Only C# class members (fields, properties, methods, nested types) and the final 'return (...)' view are permitted.",
                        WowDiagnosticSeverity.Error,
                        lineMap.GetSpan(wordStart, pos - wordStart)));
                    atStatementStart = false;
                    continue;
                }

                // Detect bare top-level call or assignment statements: Foo(); / Foo.Bar(); / Foo.Bar = 1; / x++;
                if (IsBareTopLevelExecutableStatement(source, pos, end, out var stmtEnd))
                {
                    var stmtSpan = lineMap.GetTrimmedSpan(source, wordStart, stmtEnd - wordStart);
                    diagnostics.Add(new WowDiagnostic(
                        "WOW028",
                        "Top-level executable statements are not allowed inside '@component'. Move imperative logic into a method or lifecycle override.",
                        WowDiagnosticSeverity.Error,
                        stmtSpan));
                    pos = stmtEnd;
                    atStatementStart = true;
                    continue;
                }

                atStatementStart = false;
                continue;
            }

            if (braceDepth == 0 && parenDepth == 0 && bracketDepth == 0)
            {
                atStatementStart = false;
            }
            pos++;
        }
    }

    private static bool IsDisallowedTopLevelStatementKeyword(string word) => word switch
    {
        "if" or "for" or "foreach" or "while" or "do" or "switch" or "try" or "catch" or
        "finally" or "throw" or "using" or "lock" or "break" or "continue" or "goto" or
        "yield" or "await" or "var" => true,
        _ => false
    };

    private static bool IsBareTopLevelExecutableStatement(string source, int afterFirstIdent, int end, out int stmtEnd)
    {
        stmtEnd = afterFirstIdent;
        var probe = afterFirstIdent;

        // Follow optional dotted member chain (e.g. Saving.Value or Console.WriteLine)
        while (probe < end)
        {
            WowUiLexer.SkipCSharpWhitespaceAndComments(source, ref probe, end);
            if (probe < end && source[probe] == '.')
            {
                probe++;
                WowUiLexer.SkipCSharpWhitespaceAndComments(source, ref probe, end);
                if (probe < end && (WowUiLexer.IsAsciiLetter(source[probe]) || source[probe] == '_'))
                {
                    probe++;
                    while (probe < end && WowUiLexer.IsIdentPart(source[probe])) probe++;
                    continue;
                }
                return false;
            }
            break;
        }

        WowUiLexer.SkipCSharpWhitespaceAndComments(source, ref probe, end);
        if (probe >= end) return false;

        // Pattern 1: Ident(.Ident)* (...);  (bare invocation — constructors always have '{', ':', or '=>', never ';')
        if (source[probe] == '(')
        {
            var close = FindMatchingDelimiterInCSharp(source, probe, end, '(', ')');
            if (close < 0) return false;
            var afterClose = close + 1;
            WowUiLexer.SkipCSharpWhitespaceAndComments(source, ref afterClose, end);
            if (afterClose < end && source[afterClose] == ';')
            {
                stmtEnd = afterClose + 1;
                return true;
            }
            return false;
        }

        // Pattern 2: Ident(.Ident)* = ...; / += / -= / *= / /= / ++ / --
        var c = source[probe];
        var next = probe + 1 < end ? source[probe + 1] : '\0';
        var isAssignOrMutate =
            (c == '=' && next != '=' && next != '>') ||
            ((c == '+' || c == '-' || c == '*' || c == '/' || c == '%' || c == '&' || c == '|' || c == '^') && next == '=') ||
            (c == '+' && next == '+') ||
            (c == '-' && next == '-');

        if (isAssignOrMutate)
        {
            var scan = probe;
            var p = 0;
            var b = 0;
            var br = 0;
            while (scan < end)
            {
                if (WowUiLexer.TrySkipCSharpStringLiteral(source, ref scan, end)) continue;
                if (source[scan] == '\'') { WowUiLexer.SkipCSharpCharLiteral(source, ref scan, end); continue; }
                if (source[scan] == '(') p++;
                else if (source[scan] == ')' && p > 0) p--;
                else if (source[scan] == '[') b++;
                else if (source[scan] == ']' && b > 0) b--;
                else if (source[scan] == '{') br++;
                else if (source[scan] == '}' && br > 0) br--;
                else if (source[scan] == ';' && p == 0 && b == 0 && br == 0)
                {
                    stmtEnd = scan + 1;
                    return true;
                }
                scan++;
            }
        }

        return false;
    }

    private static int FindMatchingDelimiterInCSharp(string source, int start, int end, char open, char close)
    {
        if (start >= end || source[start] != open) return -1;
        var pos = start + 1;
        var depth = 1;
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
            if (WowUiLexer.TrySkipCSharpStringLiteral(source, ref pos, end)) continue;
            if (c == '\'') { WowUiLexer.SkipCSharpCharLiteral(source, ref pos, end); continue; }

            if (c == open) depth++;
            else if (c == close)
            {
                depth--;
                if (depth == 0) return pos;
            }
            pos++;
        }
        return -1;
    }

    private static List<(int Start, int End)> SplitCSharpTopLevelCommaRanges(string source, int start, int end)
    {
        var ranges = new List<(int Start, int End)>();
        var pos = start;
        var segStart = start;
        var paren = 0;
        var bracket = 0;
        var brace = 0;
        var angle = 0;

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
            if (WowUiLexer.TrySkipCSharpStringLiteral(source, ref pos, end)) continue;
            if (c == '\'') { WowUiLexer.SkipCSharpCharLiteral(source, ref pos, end); continue; }

            if (c == '(') paren++;
            else if (c == ')' && paren > 0) paren--;
            else if (c == '[') bracket++;
            else if (c == ']' && bracket > 0) bracket--;
            else if (c == '{') brace++;
            else if (c == '}' && brace > 0) brace--;
            else if (c == '<') angle++;
            else if (c == '>' && angle > 0) angle--;
            else if (c == ',' && paren == 0 && bracket == 0 && brace == 0 && angle == 0)
            {
                ranges.Add((segStart, pos));
                segStart = pos + 1;
            }

            pos++;
        }

        ranges.Add((segStart, end));
        return ranges;
    }

    private static WowSourceSpan TrimCSharpSpan(string source, int start, int end, SourceLineMap lineMap)
    {
        var s = start;
        var e = end;
        WowUiLexer.SkipCSharpWhitespaceAndComments(source, ref s, e);

        // Trim trailing whitespace and trailing /* ... */ block comments
        while (e > s)
        {
            if (char.IsWhiteSpace(source[e - 1]))
            {
                e--;
                continue;
            }
            if (e - s >= 4 && source[e - 1] == '/' && source[e - 2] == '*')
            {
                var open = source.LastIndexOf("/*", e - 3, e - 2 - s, StringComparison.Ordinal);
                if (open >= s)
                {
                    e = open;
                    continue;
                }
            }
            break;
        }

        return e > s ? lineMap.GetSpan(s, e - s) : WowSourceSpan.Empty;
    }

    private static void ScanDeclaredSlots(
        string source,
        int start,
        int end,
        List<string> namedSlots,
        ref bool hasDefaultSlot)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pos = start;

        while (pos < end)
        {
            var c = source[pos];
            if (c == '<' && pos + 3 < end && source[pos + 1] == '!' && source[pos + 2] == '-' && source[pos + 3] == '-')
            {
                var close = source.IndexOf("-->", pos + 4, StringComparison.Ordinal);
                pos = close >= 0 && close + 3 <= end ? close + 3 : end;
                continue;
            }
            if (c == '{')
            {
                if (!WowUiLexer.TrySkipBalancedBraces(source, ref pos, end))
                {
                    pos++;
                }
                continue;
            }
            if (c == '<' && pos + 5 <= end &&
                string.Compare(source, pos + 1, "slot", 0, 4, StringComparison.Ordinal) == 0)
            {
                var after = pos + 5;
                if (after < end && (char.IsWhiteSpace(source[after]) || source[after] == '>' || source[after] == '/'))
                {
                    var scan = after;
                    string? slotName = null;
                    while (scan < end && source[scan] != '>')
                    {
                        while (scan < end && char.IsWhiteSpace(source[scan])) scan++;
                        if (scan >= end || source[scan] == '>' || (source[scan] == '/' && scan + 1 < end && source[scan + 1] == '>'))
                        {
                            break;
                        }

                        var attrStart = scan;
                        while (scan < end && !char.IsWhiteSpace(source[scan]) && source[scan] != '=' && source[scan] != '>' && source[scan] != '/')
                        {
                            scan++;
                        }
                        var attrName = source[attrStart..scan];
                        while (scan < end && char.IsWhiteSpace(source[scan])) scan++;
                        if (scan < end && source[scan] == '=')
                        {
                            scan++;
                            while (scan < end && char.IsWhiteSpace(source[scan])) scan++;
                            string? attrVal = null;
                            if (scan < end && (source[scan] == '"' || source[scan] == '\''))
                            {
                                var q = source[scan++];
                                var vStart = scan;
                                while (scan < end && source[scan] != q) scan++;
                                attrVal = source[vStart..scan];
                                if (scan < end && source[scan] == q) scan++;
                            }
                            else if (scan < end && source[scan] == '{')
                            {
                                if (!WowUiLexer.TrySkipBalancedBraces(source, ref scan, end)) scan++;
                            }
                            else
                            {
                                var vStart = scan;
                                while (scan < end && !char.IsWhiteSpace(source[scan]) && source[scan] != '>' && source[scan] != '/') scan++;
                                attrVal = source[vStart..scan];
                            }

                            if (string.Equals(attrName, "name", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(attrVal))
                            {
                                slotName = attrVal!.Trim();
                            }
                        }
                        else if (scan == attrStart)
                        {
                            scan++;
                        }
                    }

                    if (string.IsNullOrEmpty(slotName))
                    {
                        hasDefaultSlot = true;
                    }
                    else if (seen.Add(slotName!))
                    {
                        namedSlots.Add(slotName!);
                    }

                    pos = scan < end ? scan + 1 : end;
                    continue;
                }
            }

            pos++;
        }
    }

    // =========================================================================
    // 2. Style Section Header + Multi-Source CSS/LESS Compilation + Selector Validation
    // =========================================================================

    private static void ParseStyleSectionHeader(
        WowSectionSlice styleSection,
        WowUiDocument doc,
        out string lang)
    {
        var scoped = doc.SyntaxKind == WowComponentSyntaxKind.ComponentDeclaration;
        var tokenType = "AliasToken";
        lang = "css";

        for (var i = 0; i < styleSection.Attributes.Count; i++)
        {
            var attr = styleSection.Attributes[i];
            if (string.Equals(attr.Name, "scoped", StringComparison.OrdinalIgnoreCase))
            {
                scoped = !(attr.HasValue && string.Equals(attr.Value?.Trim(), "false", StringComparison.OrdinalIgnoreCase));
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
                if (rawLang is "css" or "less")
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
    }

    private static (string Lang, bool Scoped, string TokenType) ParseSecondaryStyleHeader(WowSectionSlice styleSection, WowUiDocument doc)
    {
        var lang = "css";
        var scoped = doc.StyleScoped;
        var tokenType = string.IsNullOrWhiteSpace(doc.StyleTokenType) ? "AliasToken" : doc.StyleTokenType!.Trim();

        for (var i = 0; i < styleSection.Attributes.Count; i++)
        {
            var attr = styleSection.Attributes[i];
            if (string.Equals(attr.Name, "scoped", StringComparison.OrdinalIgnoreCase))
            {
                scoped = !(attr.HasValue && string.Equals(attr.Value?.Trim(), "false", StringComparison.OrdinalIgnoreCase));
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
                }
                else
                {
                    tokenType = trimmedToken;
                    if (string.Equals(doc.StyleTokenType, "AliasToken", StringComparison.Ordinal))
                    {
                        doc.StyleTokenType = trimmedToken;
                    }
                }
            }
            else if (string.Equals(attr.Name, "lang", StringComparison.OrdinalIgnoreCase) && attr.HasValue)
            {
                var rawLang = (attr.Value ?? string.Empty).Trim().ToLowerInvariant();
                if (rawLang is "css" or "less")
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
                }
            }
        }
        return (lang, scoped, tokenType);
    }

    private static void ProcessExternalImports(
        string filePath,
        WowUiDocument doc,
        IWowUiExternalFileResolver? externalFileResolver,
        LessCompiler.LessCompilationScope sharedLessScope)
    {
        var seenStylePaths = new HashSet<string>(StringComparer.Ordinal);
        var effectiveTokenType = string.IsNullOrWhiteSpace(doc.StyleTokenType) ? "AliasToken" : doc.StyleTokenType!.Trim();

        for (var i = 0; i < doc.Imports.Count; i++)
        {
            var imp = doc.Imports[i];
            if (imp.Kind is WowImportKind.ComponentFile or WowImportKind.SvgFile)
            {
                if (externalFileResolver != null)
                {
                    var res = externalFileResolver.ResolvePath(filePath, imp.Target);
                    if (!res.IsSuccess)
                    {
                        EmitPathResolutionDiagnostic(doc.Diagnostics, imp, res);
                    }
                }
                continue;
            }

            if (imp.Kind != WowImportKind.StyleFile)
            {
                continue;
            }

            if (externalFileResolver != null)
            {
                var res = externalFileResolver.ResolvePath(filePath, imp.Target);
                if (!res.IsSuccess)
                {
                    EmitPathResolutionDiagnostic(doc.Diagnostics, imp, res);
                    continue;
                }

                if (!seenStylePaths.Add(res.NormalizedPath))
                {
                    doc.Diagnostics.Add(new WowDiagnostic(
                        "WOW024",
                        $"Duplicate stylesheet @import '{imp.Target}' in component '{doc.ComponentName}'.",
                        WowDiagnosticSeverity.Warning,
                        imp.Span));
                    continue;
                }

                if (!externalFileResolver.TryGetFileText(res.NormalizedPath, out var styleText))
                {
                    doc.Diagnostics.Add(new WowDiagnostic(
                        "WOW021",
                        $"Imported stylesheet '{imp.Target}' could not be read from project inputs.",
                        WowDiagnosticSeverity.Error,
                        imp.TargetSpan.IsEmpty ? imp.Span : imp.TargetSpan));
                    continue;
                }

                var styleFilePath = string.IsNullOrEmpty(res.ActualPath) ? res.NormalizedPath : res.ActualPath!;
                var order = doc.StyleSources.Count;
                var styleLineMap = new SourceLineMap(styleText);
                var styleRules = new List<WowCssRule>();
                var styleKeyframes = new List<WowCssKeyframesRule>();
                var styleDiags = new List<WowDiagnostic>();
                var lang = string.Equals(imp.StyleLang, "less", StringComparison.OrdinalIgnoreCase) ? "less" : "css";

                var fileLessScope = lang == "less" ? LessCompiler.CreateSharedScope() : null;
                LessCompiler.Compile(
                    styleText,
                    styleText,
                    0,
                    isLess: lang == "less",
                    styleLineMap,
                    styleRules,
                    styleDiags,
                    sourceFilePath: styleFilePath,
                    styleSourceOrder: order,
                    keyframesOut: styleKeyframes,
                    externalFileResolver: externalFileResolver,
                    sharedScope: fileLessScope);
                if (fileLessScope != null)
                {
                    sharedLessScope.MergeFrom(fileLessScope);
                }

                ValidateCssSelectors(styleRules, styleDiags);
                CssPropertyCatalog.ValidateDeclarations(styleRules, styleDiags);
                ValidateKeyframeDeclarations(styleKeyframes, styleDiags);

                for (var d = 0; d < styleDiags.Count; d++)
                {
                    doc.Diagnostics.Add(styleDiags[d].WithFilePath(styleFilePath));
                }

                var styleSource = new WowStyleSource(
                    WowStyleSourceKind.External,
                    styleFilePath,
                    imp.Target,
                    lang,
                    doc.StyleScoped,
                    effectiveTokenType,
                    styleText,
                    startLine: 1,
                    span: styleLineMap.GetSpan(0, styleText.Length),
                    order: order,
                    rules: styleRules);

                for (var kf = 0; kf < styleKeyframes.Count; kf++)
                {
                    styleSource.Keyframes.Add(styleKeyframes[kf]);
                    doc.Keyframes.Add(styleKeyframes[kf]);
                }

                doc.StyleSources.Add(styleSource);
                for (var r = 0; r < styleRules.Count; r++)
                {
                    doc.CssRules.Add(styleRules[r]);
                }
            }
            else
            {
                var dedupKey = WowUiPathResolver.TryCombineRelativePath(filePath, imp.Target, out var combined, out _)
                    ? combined
                    : WowUiPathResolver.NormalizePath(imp.Target);

                if (!seenStylePaths.Add(dedupKey))
                {
                    doc.Diagnostics.Add(new WowDiagnostic(
                        "WOW024",
                        $"Duplicate stylesheet @import '{imp.Target}' in component '{doc.ComponentName}'.",
                        WowDiagnosticSeverity.Warning,
                        imp.Span));
                }
            }
        }
    }

    private static void EmitPathResolutionDiagnostic(
        List<WowDiagnostic> diagnostics,
        WowImportDirective imp,
        WowPathResolutionResult res)
    {
        var span = imp.TargetSpan.IsEmpty ? imp.Span : imp.TargetSpan;
        switch (res.Status)
        {
            case WowPathResolutionStatus.EscapesProjectRoot:
            case WowPathResolutionStatus.RemoteOrAbsoluteUri:
            case WowPathResolutionStatus.InvalidPath:
                diagnostics.Add(new WowDiagnostic(
                    "WOW022",
                    res.ErrorMessage ?? $"Imported path '{imp.Target}' escapes the project root or uses an unsupported URI.",
                    WowDiagnosticSeverity.Error,
                    span));
                break;

            case WowPathResolutionStatus.CaseMismatch:
                diagnostics.Add(new WowDiagnostic(
                    "WOW023",
                    res.ErrorMessage ?? $"Imported file path '{imp.Target}' has a case mismatch. Actual path: '{res.ActualPath ?? res.NormalizedPath}'.",
                    WowDiagnosticSeverity.Error,
                    span));
                break;

            default:
                diagnostics.Add(new WowDiagnostic(
                    "WOW021",
                    res.ErrorMessage ?? $"Imported file '{imp.Target}' was not found or is not declared in project inputs.",
                    WowDiagnosticSeverity.Error,
                    span));
                break;
        }
    }

    private static void CompileInlineStyleSection(
        string source,
        string filePath,
        WowSectionSlice styleSection,
        string lang,
        bool scoped,
        string tokenType,
        SourceLineMap lineMap,
        WowUiDocument doc,
        IWowUiExternalFileResolver? externalFileResolver,
        LessCompiler.LessCompilationScope sharedLessScope)
    {
        var order = doc.StyleSources.Count;
        var inlineRules = new List<WowCssRule>();
        var inlineKeyframes = new List<WowCssKeyframesRule>();
        var isLess = string.Equals(lang, "less", StringComparison.OrdinalIgnoreCase);

        LessCompiler.Compile(
            source,
            styleSection.Content,
            styleSection.ContentSpan.StartOffset,
            isLess: isLess,
            lineMap,
            inlineRules,
            doc.Diagnostics,
            sourceFilePath: filePath,
            styleSourceOrder: order,
            keyframesOut: inlineKeyframes,
            externalFileResolver: externalFileResolver,
            sharedScope: isLess ? sharedLessScope : null);

        ValidateCssSelectors(inlineRules, doc.Diagnostics);
        CssPropertyCatalog.ValidateDeclarations(inlineRules, doc.Diagnostics);
        ValidateKeyframeDeclarations(inlineKeyframes, doc.Diagnostics);

        if (!string.IsNullOrWhiteSpace(styleSection.Content))
        {
            var effectiveTokenType = string.IsNullOrWhiteSpace(tokenType) ? "AliasToken" : tokenType.Trim();
            var inlineSource = new WowStyleSource(
                WowStyleSourceKind.Inline,
                filePath,
                importPath: null,
                lang,
                scoped,
                effectiveTokenType,
                styleSection.Content,
                styleSection.ContentSpan.StartLine,
                styleSection.ContentSpan,
                order,
                inlineRules);
            for (var kf = 0; kf < inlineKeyframes.Count; kf++)
            {
                inlineSource.Keyframes.Add(inlineKeyframes[kf]);
            }
            doc.StyleSources.Add(inlineSource);
        }

        for (var i = 0; i < inlineRules.Count; i++)
        {
            doc.CssRules.Add(inlineRules[i]);
        }
        for (var kf = 0; kf < inlineKeyframes.Count; kf++)
        {
            doc.Keyframes.Add(inlineKeyframes[kf]);
        }
    }

    private static void ValidateKeyframeDeclarations(List<WowCssKeyframesRule> keyframes, List<WowDiagnostic> diagnostics)
    {
        if (keyframes.Count == 0) return;
        var syntheticRules = new List<WowCssRule>();
        for (var i = 0; i < keyframes.Count; i++)
        {
            var kf = keyframes[i];
            for (var s = 0; s < kf.Stops.Count; s++)
            {
                var stop = kf.Stops[s];
                var syn = new WowCssRule($"@keyframes {kf.Name}", kf.Line, stop.Span, kf.SourceFilePath);
                for (var d = 0; d < stop.Declarations.Count; d++)
                {
                    syn.Declarations.Add(stop.Declarations[d]);
                }
                syntheticRules.Add(syn);
            }
        }
        CssPropertyCatalog.ValidateDeclarations(syntheticRules, diagnostics);
    }

    /// <summary>Validates CSS selectors in standalone imported <c>.css</c>/<c>.less</c> rules (emits <c>WOW009</c>).</summary>
    public static void ValidateExternalCssSelectors(List<WowCssRule> rules, List<WowDiagnostic> diagnostics)
        => ValidateCssSelectors(rules, diagnostics);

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

            ValidateParsedSelectorList(parsed, rule.Selector, rule.SelectorSpan, diagnostics);
        }
    }

    private static void ValidateParsedSelectorList(
        List<ParsedComplexSelector> parsed,
        string originalSelector,
        WowSourceSpan span,
        List<WowDiagnostic> diagnostics)
    {
        for (var s = 0; s < parsed.Count; s++)
        {
            var segments = parsed[s].Segments;
            for (var j = 0; j < segments.Count; j++)
            {
                var seg = segments[j];
                for (var p = 0; p < seg.PseudoClasses.Count; p++)
                {
                    var pseudo = seg.PseudoClasses[p];
                    var parenIdx = pseudo.IndexOf('(');
                    if (parenIdx > 0 && pseudo[^1] == ')')
                    {
                        var fnName = pseudo[..parenIdx];
                        var inner = pseudo.Substring(parenIdx + 1, pseudo.Length - parenIdx - 2).Trim();
                        if (fnName is "nth-child" or "nth-last-child")
                        {
                            if (!CssSelectorParser.TryParseNthExpression(inner, out _, out _))
                            {
                                diagnostics.Add(new WowDiagnostic(
                                    "WOW009",
                                    $"Invalid An+B expression '{inner}' in ':{fnName}(...)' in selector '{originalSelector}'.",
                                    WowDiagnosticSeverity.Error,
                                    span));
                            }
                            continue;
                        }
                        if (fnName is "not" or "is" or "where")
                        {
                            if (!CssSelectorParser.TryParseSelectorList(inner, out var innerList, out var innerErr))
                            {
                                diagnostics.Add(new WowDiagnostic(
                                    "WOW009",
                                    $"Invalid selector inside ':{fnName}(...)' in '{originalSelector}': {innerErr}",
                                    WowDiagnosticSeverity.Error,
                                    span));
                            }
                            else
                            {
                                ValidateParsedSelectorList(innerList, originalSelector, span, diagnostics);
                            }
                            continue;
                        }
                    }

                    if (!IsSupportedPseudoClass(pseudo))
                    {
                        diagnostics.Add(new WowDiagnostic(
                            "WOW009",
                            $"Unsupported pseudo-class ':{pseudo}' in selector '{originalSelector}'.",
                            WowDiagnosticSeverity.Warning,
                            span));
                    }
                }

                for (var a = 0; a < seg.Attributes.Count; a++)
                {
                    var attrName = seg.Attributes[a].Name;
                    if (!attrName.StartsWith("data-", StringComparison.Ordinal))
                    {
                        diagnostics.Add(new WowDiagnostic(
                            "WOW009",
                            $"Only [data-*] attribute selectors are supported; found '[{attrName}]' in '{originalSelector}'.",
                            WowDiagnosticSeverity.Warning,
                            span));
                    }
                }
            }
        }
    }

    private static bool IsSupportedPseudoClass(string pseudo)
        => pseudo is "hover" or
           "active" or
           "focus" or
           "focus-visible" or
           "focus-within" or
           "disabled" or
           "enabled" or
           "checked" or
           "selected" or
           "loading" or
           "dragging" or
           "drag-over" or
           "first-child" or
           "last-child" or
           "only-child" or
           "empty";

    // =========================================================================
    // 3. Recursive-Descent Template AST Parser with Ancestor-Unwind Recovery
    // =========================================================================

    private sealed class TemplateRecursiveParser(
        string source,
        int start,
        int end,
        SourceLineMap lineMap,
        List<WowDiagnostic> diagnostics)
    {
        private readonly string _source = source;
        private readonly int _end = end;
        private readonly SourceLineMap _lineMap = lineMap;
        private readonly List<WowDiagnostic> _diagnostics = diagnostics;
        private readonly List<string> _openElementStack = [];
        private int _pos = start;

        public List<WowTemplateNode> ParseRoot(bool stopOnCloseParen = false)
        {
            return ParseNodeList(stopOnCloseBrace: false, stopOnSwitchArm: false, stopOnCloseParen: stopOnCloseParen, currentElementTag: null, out _);
        }

        private List<WowTemplateNode> ParseNodeList(
            bool stopOnCloseBrace,
            bool stopOnSwitchArm,
            string? currentElementTag,
            out WowSourceSpan matchedCloseTagSpan)
            => ParseNodeList(stopOnCloseBrace, stopOnSwitchArm, stopOnCloseParen: false, currentElementTag, out matchedCloseTagSpan);

        private List<WowTemplateNode> ParseNodeList(
            bool stopOnCloseBrace,
            bool stopOnSwitchArm,
            bool stopOnCloseParen,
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

                // Terminate C+D 'return (...)' cleanly on ')' only at root level when no open elements or control blocks remain
                if (stopOnCloseParen && currentElementTag is null && _openElementStack.Count == 0 && c == ')')
                {
                    break;
                }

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
                    var closingName = _source[(closeStart + 2)..gt].Trim();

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
                var textNode = ParseTextNode(
                    textStart,
                    stopOnCloseBrace && currentElementTag is null,
                    stopOnCloseParen && currentElementTag is null && _openElementStack.Count == 0);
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

            var tagName = _source[nameStart.._pos];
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

            Dictionary<string, string>? seenCustomEventAttrs = elem.IsCustomComponent
                ? [with(StringComparer.OrdinalIgnoreCase)]
                : null;

            for (var i = 0; i < attributes.Count; i++)
            {
                var a = attributes[i];
                if (seenCustomEventAttrs != null && IsEventLikeAttributeName(a.Name))
                {
                    if (seenCustomEventAttrs.TryGetValue(a.Name, out var existingEventAttr))
                    {
                        _diagnostics.Add(new WowDiagnostic(
                            "WOW029",
                            $"Duplicate event attribute '{a.Name}' on component '<{tagName}>' conflicts with '{existingEventAttr}'. Specify each event handler only once.",
                            WowDiagnosticSeverity.Error,
                            a.Span));
                    }
                    else
                    {
                        seenCustomEventAttrs[a.Name] = a.Name;
                    }
                }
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

            var name = _source[attrStart.._pos];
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

                    var rawVal = _source[valStart..valEnd];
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
                var bareVal = _source[bareStart.._pos];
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
                bindingTarget = name["class:".Length..];
                return WowAttributeKind.ClassBinding;
            }
            if (name.StartsWith("bind:", StringComparison.Ordinal))
            {
                bindingTarget = name["bind:".Length..];
                return WowAttributeKind.Bind;
            }
            if (name.StartsWith("style:", StringComparison.Ordinal))
            {
                bindingTarget = name["style:".Length..];
                return WowAttributeKind.StyleBinding;
            }
            if (name.StartsWith("state:", StringComparison.Ordinal))
            {
                bindingTarget = name["state:".Length..];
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
                var lhs = firstClause[..inIdx].Trim();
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

                var label = clauseText[..colon].Trim();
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
                return [];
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

        private static bool IsEventLikeAttributeName(string name)
            => name.Length > 2
               && (name[0] == 'o' || name[0] == 'O')
               && name[1] == 'n'
               && name[2] >= 'A' && name[2] <= 'Z';

        private WowTemplateTextNode? ParseTextNode(int textStart, bool stopOnCloseBrace, bool stopOnCloseParen = false)
        {
            while (_pos < _end)
            {
                var c = _source[_pos];
                if (c is '<' or '{') break;
                if (stopOnCloseBrace && c == '}') break;
                if (stopOnCloseParen && c == ')') break;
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
            var i = start;
            while (i < _end)
            {
                var c = _source[i];
                if (inQuote != '\0')
                {
                    if (c == inQuote) inQuote = '\0';
                    i++;
                    continue;
                }
                if (c is '"' or '\'')
                {
                    inQuote = c;
                    i++;
                    continue;
                }
                if (c == '{')
                {
                    if (!WowUiLexer.TrySkipBalancedBraces(_source, ref i, _end))
                    {
                        return -1;
                    }
                    continue;
                }
                if (c == '>') return i;
                i++;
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
            var start = 0;
            var len = text.Length;
            var i = 0;
            while (i < len)
            {
                var c = text[i];
                if (c is '"' or '@' or '$' && WowUiLexer.TrySkipCSharpStringLiteral(text, ref i, len))
                {
                    continue;
                }
                if (c == '\'')
                {
                    WowUiLexer.SkipCSharpCharLiteral(text, ref i, len);
                    continue;
                }
                if (c == '(') paren++;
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
                i++;
            }
            ranges.Add((start, len - start));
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
            => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or
               >= '0' and <= '9' or '-' or '_' or '.';

        private static bool IsAttributeNameChar(char c)
            => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or
               >= '0' and <= '9' or '-' or '_' or ':' or '@';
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
            else if (c is ',' or ' ' or '\t')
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
