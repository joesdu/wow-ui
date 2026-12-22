using System.Diagnostics;
using System.Globalization;
using WowUI.Compiler.Core;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.HotReload;

/// <summary>Classifies an edit to a .wowui single-file component.</summary>
public enum WowUiChangeClassification : byte
{
    /// <summary>No semantic change across directives, script, template, or style.</summary>
    Unchanged = 0,

    /// <summary>Only the &lt;style&gt; section changed; eligible for sub-100ms zero-remount stylesheet hot swap.</summary>
    StyleOnly = 1,

    /// <summary>Directives, &lt;script&gt;, &lt;template&gt;, or style attributes changed; requires full remount.</summary>
    Structural = 2,

    /// <summary>The updated .wowui source contains fatal parse errors; retain previous valid UI and styles.</summary>
    ParseError = 3
}

/// <summary>Diagnostic produced while parsing or evaluating a hot-reloaded stylesheet source.</summary>
public readonly record struct HotReloadStyleDiagnostic(
    string Code,
    string Message,
    int Line,
    string? FilePath = null,
    int Column = 0);

/// <summary>Result of evaluating a .wowui &lt;style&gt; section (and any imported external stylesheets) into a <see cref="ResolvedStyleSheet"/>.</summary>
public sealed class HotReloadStyleEvaluationResult
{
    public HotReloadStyleEvaluationResult(
        bool succeeded,
        ResolvedStyleSheet? styleSheet,
        IReadOnlyList<HotReloadStyleDiagnostic> diagnostics,
        double elapsedMs)
    {
        Succeeded = succeeded;
        StyleSheet = styleSheet;
        Diagnostics = diagnostics;
        ElapsedMs = elapsedMs;
    }

    /// <summary>True when a valid <see cref="ResolvedStyleSheet"/> was produced.</summary>
    public bool Succeeded { get; }

    /// <summary>Evaluated stylesheet when <see cref="Succeeded"/> is true; otherwise null.</summary>
    public ResolvedStyleSheet? StyleSheet { get; }

    /// <summary>Any parse or evaluation diagnostics collected while evaluating component stylesheets.</summary>
    public IReadOnlyList<HotReloadStyleDiagnostic> Diagnostics { get; }

    /// <summary>Parse + evaluation wall time in milliseconds.</summary>
    public double ElapsedMs { get; }
}

/// <summary>
/// Optional reflection-free custom token resolver plug-in for <see cref="HotReloadStyleEvaluator"/>.
/// Allows dev-time hosts (such as <c>WowUI.PreviewHost</c>) to evaluate component-specific <c>token="ButtonToken"</c>
/// / <c>token="ArcButtonToken"</c> / custom <c>[DesignToken]</c> expressions without breaking Native AOT safety.
/// </summary>
public interface IHotReloadTokenResolver
{
    /// <summary>Attempts to resolve a numeric token expression (e.g. <c>token.ControlHeight</c>) to a float value.</summary>
    bool TryResolveFloat(string expression, out float value);

    /// <summary>Attempts to resolve a color token expression (e.g. <c>token.DefaultBg</c>) to a <see cref="ColorRgba"/>.</summary>
    bool TryResolveColor(string expression, out ColorRgba color);

    /// <summary>Attempts to resolve a shadow token expression (e.g. <c>token.RestingShadow</c>) to a <see cref="BoxShadowToken"/>.</summary>
    bool TryResolveBoxShadow(string expression, out BoxShadowToken shadow);

    /// <summary>
    /// When true, unresolved custom token expressions emit non-fatal diagnostics instead of aborting
    /// the entire stylesheet evaluation with <c>WOWHR04</c>.
    /// </summary>
    bool SuppressFatalCustomTokenError => false;
}

/// <summary>
/// 100% reflection-free runtime evaluator for legacy and C+D .wowui inline and imported external stylesheets backed by <see cref="WowUiParser"/>.
/// Resolves {token.*} expressions against the active <see cref="AliasToken"/> via a compiled static switch table,
/// and optionally delegates custom component token expressions to an <see cref="IHotReloadTokenResolver"/>.
/// </summary>
public static class HotReloadStyleEvaluator
{
    /// <summary>
    /// Compares two pre-parsed <see cref="WowUiDocument"/> snapshots to determine whether only styles (inline or external) changed.
    /// </summary>
    public static WowUiChangeClassification ClassifyChange(WowUiDocument previousDocument, WowUiDocument nextDocument)
    {
        ArgumentNullException.ThrowIfNull(previousDocument);
        ArgumentNullException.ThrowIfNull(nextDocument);

        if (HasFatalDiagnostics(nextDocument))
        {
            return WowUiChangeClassification.ParseError;
        }

        if (!HasSameStructuralSections(previousDocument, nextDocument))
        {
            return WowUiChangeClassification.Structural;
        }

        return HasSameStyles(previousDocument, nextDocument)
            ? WowUiChangeClassification.Unchanged
            : WowUiChangeClassification.StyleOnly;
    }

    /// <summary>
    /// Compares two versions of a .wowui file to determine whether only styles changed.
    /// </summary>
    public static WowUiChangeClassification ClassifyChange(string previousSource, string nextSource, string filePath = "Component.wowui")
        => ClassifyChange(previousSource, nextSource, filePath, externalFileResolver: null);

    /// <summary>
    /// Compares two versions of a .wowui file (resolving external imports via <paramref name="externalFileResolver"/>)
    /// to determine whether only styles changed.
    /// </summary>
    public static WowUiChangeClassification ClassifyChange(
        string previousSource,
        string nextSource,
        string filePath,
        IWowUiExternalFileResolver? externalFileResolver)
    {
        ArgumentNullException.ThrowIfNull(previousSource);
        ArgumentNullException.ThrowIfNull(nextSource);

        if (string.Equals(previousSource, nextSource, StringComparison.Ordinal))
        {
            return WowUiChangeClassification.Unchanged;
        }

        var prevDoc = WowUiParser.Parse(filePath, previousSource, externalFileResolver);
        var nextDoc = WowUiParser.Parse(filePath, nextSource, externalFileResolver);
        return ClassifyChange(prevDoc, nextDoc);
    }

    /// <summary>
    /// Parses a .wowui document and evaluates its stylesheet rules against <paramref name="theme"/>
    /// without reflection or code generation.
    /// </summary>
    public static HotReloadStyleEvaluationResult EvaluateStyle(
        string filePath,
        string source,
        ushort scopeId,
        in ResolvedTheme theme)
        => EvaluateStyle(filePath, source, scopeId, in theme, externalFileResolver: null);

    /// <summary>
    /// Parses a .wowui document (resolving any external <c>@import</c> stylesheets via <paramref name="externalFileResolver"/>)
    /// and evaluates all merged stylesheet rules in cascade order against <paramref name="theme"/>
    /// without reflection or code generation.
    /// </summary>
    public static HotReloadStyleEvaluationResult EvaluateStyle(
        string filePath,
        string source,
        ushort scopeId,
        in ResolvedTheme theme,
        IWowUiExternalFileResolver? externalFileResolver)
        => EvaluateStyle(filePath, source, scopeId, in theme, externalFileResolver, customTokenResolver: null);

    /// <summary>
    /// Parses a .wowui document (resolving external imports via <paramref name="externalFileResolver"/>)
    /// and evaluates all merged stylesheet rules using an optional <paramref name="customTokenResolver"/>.
    /// </summary>
    public static HotReloadStyleEvaluationResult EvaluateStyle(
        string filePath,
        string source,
        ushort scopeId,
        in ResolvedTheme theme,
        IWowUiExternalFileResolver? externalFileResolver,
        IHotReloadTokenResolver? customTokenResolver)
    {
        ArgumentNullException.ThrowIfNull(filePath);
        ArgumentNullException.ThrowIfNull(source);

        var t0 = Stopwatch.GetTimestamp();
        var doc = WowUiParser.Parse(filePath, source, externalFileResolver);
        return EvaluateDocument(doc, scopeId, in theme, customTokenResolver, t0);
    }

    /// <summary>
    /// Evaluates a pre-parsed <see cref="WowUiDocument"/>'s merged stylesheet rules against <paramref name="theme"/>
    /// without re-parsing the source file.
    /// </summary>
    public static HotReloadStyleEvaluationResult EvaluateDocument(
        WowUiDocument doc,
        ushort scopeId,
        in ResolvedTheme theme)
    {
        ArgumentNullException.ThrowIfNull(doc);
        return EvaluateDocument(doc, scopeId, in theme, customTokenResolver: null, Stopwatch.GetTimestamp());
    }

    /// <summary>
    /// Evaluates a pre-parsed <see cref="WowUiDocument"/>'s merged stylesheet rules against <paramref name="theme"/>
    /// with an optional <paramref name="customTokenResolver"/> for component-scoped token types.
    /// </summary>
    public static HotReloadStyleEvaluationResult EvaluateDocument(
        WowUiDocument doc,
        ushort scopeId,
        in ResolvedTheme theme,
        IHotReloadTokenResolver? customTokenResolver)
    {
        ArgumentNullException.ThrowIfNull(doc);
        return EvaluateDocument(doc, scopeId, in theme, customTokenResolver, Stopwatch.GetTimestamp());
    }

    private static HotReloadStyleEvaluationResult EvaluateDocument(
        WowUiDocument doc,
        ushort scopeId,
        in ResolvedTheme theme,
        IHotReloadTokenResolver? customTokenResolver,
        long startTimestamp)
    {
        var diagnostics = new List<HotReloadStyleDiagnostic>();
        var hasFatalError = false;
        var docFilePath = string.IsNullOrEmpty(doc.FilePath) ? null : doc.FilePath;
        var lenientMode = customTokenResolver?.SuppressFatalCustomTokenError == true;

        for (var i = 0; i < doc.Diagnostics.Count; i++)
        {
            var d = doc.Diagnostics[i];
            var diagFilePath = !string.IsNullOrEmpty(d.FilePath) ? d.FilePath : docFilePath;
            diagnostics.Add(new HotReloadStyleDiagnostic(d.Code, d.Message, d.Line, diagFilePath, d.Column));
            if (d.Severity == WowDiagnosticSeverity.Error && !lenientMode)
            {
                hasFatalError = true;
            }
        }

        if (hasFatalError)
        {
            return new HotReloadStyleEvaluationResult(
                succeeded: false,
                styleSheet: null,
                diagnostics: diagnostics,
                elapsedMs: ElapsedMs(startTimestamp, Stopwatch.GetTimestamp()));
        }

        var hasInlineSource = false;
        for (var i = 0; i < doc.StyleSources.Count; i++)
        {
            var src = doc.StyleSources[i];
            if (src.Kind == WowStyleSourceKind.Inline)
            {
                hasInlineSource = true;
            }

            if (!HasBalancedBraces(src.RawText, src.StartLine, out var errLine, out var errCol))
            {
                var srcFilePath = !string.IsNullOrEmpty(src.FilePath) ? src.FilePath : docFilePath;
                var label = src.Kind == WowStyleSourceKind.External
                    ? $"external stylesheet '{src.ImportPath ?? src.FilePath}'"
                    : "<style> block";
                diagnostics.Add(new HotReloadStyleDiagnostic(
                    "WOWHR01",
                    $"Unbalanced braces in {label}; keeping previous valid stylesheet.",
                    errLine,
                    srcFilePath,
                    errCol));
                return new HotReloadStyleEvaluationResult(
                    succeeded: false,
                    styleSheet: null,
                    diagnostics: diagnostics,
                    elapsedMs: ElapsedMs(startTimestamp, Stopwatch.GetTimestamp()));
            }
        }

        if (!hasInlineSource && !HasBalancedBraces(doc.StyleRaw, doc.StyleStartLine, out var rawErrLine, out var rawErrCol))
        {
            diagnostics.Add(new HotReloadStyleDiagnostic(
                "WOWHR01",
                "Unbalanced braces in <style> block; keeping previous valid stylesheet.",
                rawErrLine,
                docFilePath,
                rawErrCol));
            return new HotReloadStyleEvaluationResult(
                succeeded: false,
                styleSheet: null,
                diagnostics: diagnostics,
                elapsedMs: ElapsedMs(startTimestamp, Stopwatch.GetTimestamp()));
        }

        var effectiveScopeId = doc.StyleScoped ? scopeId : (ushort)0;
        var builder = new StyleSheetBuilder(effectiveScopeId, theme.ThemeHash);
        var token = theme.Alias;
        var isCustomComponentToken = !string.IsNullOrWhiteSpace(doc.StyleTokenType)
            && !string.Equals(doc.StyleTokenType.Trim(), "AliasToken", StringComparison.Ordinal)
            && !string.Equals(doc.StyleTokenType.Trim(), "MapToken", StringComparison.Ordinal)
            && !string.Equals(doc.StyleTokenType.Trim(), "SeedToken", StringComparison.Ordinal);

        for (var k = 0; k < doc.Keyframes.Count; k++)
        {
            var kf = EvaluateKeyframesRule(doc.Keyframes[k], in token, customTokenResolver);
            if (kf is not null)
            {
                builder.Keyframe(kf);
            }
        }

        for (var i = 0; i < doc.CssRules.Count; i++)
        {
            var rule = doc.CssRules[i];
            if (rule.Declarations.Count == 0) continue;

            var ruleSourceFile = !string.IsNullOrEmpty(rule.SourceFilePath)
                ? rule.SourceFilePath
                : docFilePath;

            if (!StyleSelector.TryParseList(rule.Selector, out var selectors, out var selectorError) || selectors is null)
            {
                var selectorCol = rule.SelectorSpan.IsEmpty ? 0 : rule.SelectorSpan.StartColumn;
                diagnostics.Add(new HotReloadStyleDiagnostic(
                    "WOWHR02",
                    $"Invalid CSS selector '{rule.Selector}': {selectorError}",
                    rule.Line,
                    ruleSourceFile,
                    selectorCol));
                if (!lenientMode)
                {
                    hasFatalError = true;
                }
                continue;
            }

            List<WowCssDeclaration>? normalDecls = null;
            List<WowCssDeclaration>? importantDecls = null;
            for (var d = 0; d < rule.Declarations.Count; d++)
            {
                var decl = rule.Declarations[d];
                if (decl.IsImportant) (importantDecls ??= new List<WowCssDeclaration>()).Add(decl);
                else (normalDecls ??= new List<WowCssDeclaration>()).Add(decl);
            }

            for (var s = 0; s < selectors.Length; s++)
            {
                if (normalDecls is { Count: > 0 })
                {
                    var rb = builder.Rule(selectors[s]).FromSource(ruleSourceFile, rule.Line);
                    if (!string.IsNullOrEmpty(rule.MediaQuery))
                    {
                        rb = rb.Media(rule.MediaQuery!);
                    }
                    if (!ApplyDeclarations(rb, normalDecls, in token, isCustomComponentToken, customTokenResolver, ruleSourceFile, diagnostics))
                    {
                        hasFatalError = true;
                    }
                }
                if (importantDecls is { Count: > 0 })
                {
                    var rb = builder.Rule(selectors[s]).FromSource(ruleSourceFile, rule.Line).Important();
                    if (!string.IsNullOrEmpty(rule.MediaQuery))
                    {
                        rb = rb.Media(rule.MediaQuery!);
                    }
                    if (!ApplyDeclarations(rb, importantDecls, in token, isCustomComponentToken, customTokenResolver, ruleSourceFile, diagnostics))
                    {
                        hasFatalError = true;
                    }
                }
            }
        }

        if (hasFatalError)
        {
            return new HotReloadStyleEvaluationResult(
                succeeded: false,
                styleSheet: null,
                diagnostics: diagnostics,
                elapsedMs: ElapsedMs(startTimestamp, Stopwatch.GetTimestamp()));
        }

        var sheet = builder.Build();
        return new HotReloadStyleEvaluationResult(
            succeeded: true,
            styleSheet: sheet,
            diagnostics: diagnostics,
            elapsedMs: ElapsedMs(startTimestamp, Stopwatch.GetTimestamp()));
    }

    internal static bool HasFatalDiagnostics(WowUiDocument doc)
    {
        for (var i = 0; i < doc.Diagnostics.Count; i++)
        {
            if (doc.Diagnostics[i].Severity == WowDiagnosticSeverity.Error)
            {
                return true;
            }
        }
        return false;
    }

    internal static bool HasSameNonTemplateSections(WowUiDocument a, WowUiDocument b)
    {
        if (a.SyntaxKind != b.SyntaxKind) return false;
        if (!string.Equals(a.ComponentName, b.ComponentName, StringComparison.Ordinal)) return false;
        if (a.HasExplicitComponentName != b.HasExplicitComponentName) return false;
        if (!string.Equals(a.Namespace, b.Namespace, StringComparison.Ordinal)) return false;
        if (a.StyleScoped != b.StyleScoped) return false;
        if (!string.Equals(a.StyleTokenType, b.StyleTokenType, StringComparison.Ordinal)) return false;
        if (!string.Equals(a.StyleLang, b.StyleLang, StringComparison.Ordinal)) return false;
        if (!string.Equals(a.BaseType, b.BaseType, StringComparison.Ordinal)) return false;
        if (!string.Equals(a.StyleKeyName, b.StyleKeyName, StringComparison.Ordinal)) return false;
        if (a.CodeBehindHooks != b.CodeBehindHooks) return false;
        if (!string.Equals(NormalizeText(a.ScriptCode), NormalizeText(b.ScriptCode), StringComparison.Ordinal)) return false;

        if (a.Usings.Count != b.Usings.Count) return false;
        for (var i = 0; i < a.Usings.Count; i++)
        {
            if (!string.Equals(a.Usings[i], b.Usings[i], StringComparison.Ordinal)) return false;
        }

        if (a.UsingDirectives.Count != b.UsingDirectives.Count) return false;
        for (var i = 0; i < a.UsingDirectives.Count; i++)
        {
            var ua = a.UsingDirectives[i];
            var ub = b.UsingDirectives[i];
            if (ua.IsAlias != ub.IsAlias
                || ua.IsStatic != ub.IsStatic
                || !string.Equals(ua.RawText, ub.RawText, StringComparison.Ordinal)
                || !string.Equals(ua.Alias, ub.Alias, StringComparison.Ordinal)
                || !string.Equals(ua.Target, ub.Target, StringComparison.Ordinal))
            {
                return false;
            }
        }

        if (a.Imports.Count != b.Imports.Count) return false;
        for (var i = 0; i < a.Imports.Count; i++)
        {
            var ia = a.Imports[i];
            var ib = b.Imports[i];
            if (ia.Kind != ib.Kind
                || !string.Equals(ia.Alias, ib.Alias, StringComparison.Ordinal)
                || !string.Equals(ia.Target, ib.Target, StringComparison.Ordinal)
                || !string.Equals(ia.StyleLang, ib.StyleLang, StringComparison.Ordinal))
            {
                return false;
            }
        }

        if (a.TypeParams.Count != b.TypeParams.Count) return false;
        for (var i = 0; i < a.TypeParams.Count; i++)
        {
            if (!string.Equals(a.TypeParams[i].Name, b.TypeParams[i].Name, StringComparison.Ordinal) ||
                !string.Equals(a.TypeParams[i].ConstraintClause, b.TypeParams[i].ConstraintClause, StringComparison.Ordinal))
            {
                return false;
            }
        }

        if (a.Params.Count != b.Params.Count) return false;
        for (var i = 0; i < a.Params.Count; i++)
        {
            var pa = a.Params[i];
            var pb = b.Params[i];
            if (!string.Equals(pa.TypeName, pb.TypeName, StringComparison.Ordinal) ||
                !string.Equals(pa.PropertyName, pb.PropertyName, StringComparison.Ordinal) ||
                !string.Equals(pa.DefaultExpression, pb.DefaultExpression, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    internal static bool HasSameStyles(WowUiDocument a, WowUiDocument b)
        => string.Equals(NormalizeText(a.StyleRaw), NormalizeText(b.StyleRaw), StringComparison.Ordinal)
           && HasSameStyleSources(a.StyleSources, b.StyleSources);

    private static bool HasSameStructuralSections(WowUiDocument a, WowUiDocument b)
        => HasSameNonTemplateSections(a, b)
           && string.Equals(NormalizeText(a.TemplateRaw), NormalizeText(b.TemplateRaw), StringComparison.Ordinal);

    private static bool HasSameStyleSources(List<WowStyleSource> a, List<WowStyleSource> b)
    {
        if (a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++)
        {
            var sa = a[i];
            var sb = b[i];
            if (sa.Kind != sb.Kind
                || sa.Scoped != sb.Scoped
                || !string.Equals(sa.FilePath, sb.FilePath, StringComparison.Ordinal)
                || !string.Equals(sa.ImportPath, sb.ImportPath, StringComparison.Ordinal)
                || !string.Equals(sa.Lang, sb.Lang, StringComparison.Ordinal)
                || !string.Equals(sa.TokenType, sb.TokenType, StringComparison.Ordinal)
                || !string.Equals(NormalizeText(sa.RawText), NormalizeText(sb.RawText), StringComparison.Ordinal))
            {
                return false;
            }
        }
        return true;
    }

    private static string NormalizeText(string? text)
        => string.IsNullOrEmpty(text) ? string.Empty : text.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();

    private static bool HasBalancedBraces(string css, int startLine, out int errorLine, out int errorColumn)
    {
        var line = Math.Max(1, startLine);
        var col = 1;
        var lastOpenLine = line;
        var lastOpenCol = col;
        var depth = 0;
        var inBlockComment = false;
        var inLineComment = false;
        var quote = '\0';

        for (var i = 0; i < css.Length; i++)
        {
            var ch = css[i];
            var curLine = line;
            var curCol = col;

            if (ch == '\n')
            {
                line++;
                col = 1;
            }
            else if (ch == '\r')
            {
                if (i + 1 >= css.Length || css[i + 1] != '\n')
                {
                    line++;
                }
                col = 1;
            }
            else
            {
                col++;
            }

            if (inLineComment)
            {
                if (ch == '\r' || ch == '\n') inLineComment = false;
                continue;
            }
            if (inBlockComment)
            {
                if (i + 1 < css.Length && ch == '*' && css[i + 1] == '/')
                {
                    inBlockComment = false;
                    i++;
                    col++;
                }
                continue;
            }
            if (quote != '\0')
            {
                if (ch == '\\' && i + 1 < css.Length)
                {
                    i++;
                    if (css[i] == '\n')
                    {
                        line++;
                        col = 1;
                    }
                    else
                    {
                        col++;
                    }
                    continue;
                }
                if (ch == quote) quote = '\0';
                continue;
            }

            if (ch == '"' || ch == '\'')
            {
                quote = ch;
                lastOpenLine = curLine;
                lastOpenCol = curCol;
                continue;
            }
            if (i + 1 < css.Length && ch == '/' && css[i + 1] == '*')
            {
                inBlockComment = true;
                lastOpenLine = curLine;
                lastOpenCol = curCol;
                i++;
                col++;
                continue;
            }
            if (i + 1 < css.Length && ch == '/' && css[i + 1] == '/')
            {
                inLineComment = true;
                i++;
                col++;
                continue;
            }

            if (ch == '{')
            {
                if (depth == 0)
                {
                    lastOpenLine = curLine;
                    lastOpenCol = curCol;
                }
                depth++;
            }
            else if (ch == '}')
            {
                depth--;
                if (depth < 0)
                {
                    errorLine = curLine;
                    errorColumn = curCol;
                    return false;
                }
            }
        }

        if (depth != 0 || inBlockComment || quote != '\0')
        {
            errorLine = lastOpenLine;
            errorColumn = lastOpenCol;
            return false;
        }

        errorLine = 0;
        errorColumn = 0;
        return true;
    }

    private static bool ApplyDeclarations(
        StyleSheetBuilder.RuleBuilder rb,
        List<WowCssDeclaration> declarations,
        in AliasToken token,
        bool isCustomComponentToken,
        IHotReloadTokenResolver? customTokenResolver,
        string? sourceFilePath,
        List<HotReloadStyleDiagnostic> diagnostics)
    {
        var noFatalTokenError = true;
        var suppressFatal = customTokenResolver?.SuppressFatalCustomTokenError == true;

        void RecordValueDiag(string propName, string rawValue, WowCssDeclaration decl)
        {
            var col = !decl.ValueSpan.IsEmpty
                ? decl.ValueSpan.StartColumn
                : (!decl.PropertySpan.IsEmpty ? decl.PropertySpan.StartColumn : 0);

            if (isCustomComponentToken && rawValue.Contains("token.", StringComparison.Ordinal))
            {
                diagnostics.Add(new HotReloadStyleDiagnostic(
                    "WOWHR04",
                    $"Custom component token expression '{rawValue}' for '{propName}' requires full hot reload; keeping previous valid stylesheet.",
                    decl.Line,
                    sourceFilePath,
                    col));
                if (!suppressFatal)
                {
                    noFatalTokenError = false;
                }
                return;
            }
            diagnostics.Add(new HotReloadStyleDiagnostic(
                "WOWHR03",
                $"Invalid {propName} '{rawValue}'.",
                decl.Line,
                sourceFilePath,
                col));
        }

        for (var i = 0; i < declarations.Count; i++)
        {
            var d = declarations[i];
            var rawProp = d.Property.Trim();
            var prop = rawProp.ToLowerInvariant();
            var raw = d.RawValue.Trim();

            if (CssPropertyCatalog.IsCustomPropertyName(rawProp))
            {
                rb.CustomProperty(rawProp, raw);
                continue;
            }
            if (CssPropertyCatalog.ContainsCssVarFunction(raw))
            {
                rb.VarProperty(prop, raw);
                continue;
            }

            switch (prop)
            {
                case "flex-direction":
                    if (string.Equals(raw, "row", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(raw, "row-reverse", StringComparison.OrdinalIgnoreCase))
                        rb.FlexRow();
                    else if (string.Equals(raw, "column", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(raw, "column-reverse", StringComparison.OrdinalIgnoreCase))
                        rb.FlexColumn();
                    else
                    {
                        var col = !d.ValueSpan.IsEmpty
                            ? d.ValueSpan.StartColumn
                            : (!d.PropertySpan.IsEmpty ? d.PropertySpan.StartColumn : 0);
                        diagnostics.Add(new HotReloadStyleDiagnostic(
                            "WOWHR03",
                            $"Unknown flex-direction '{raw}'.",
                            d.Line,
                            sourceFilePath,
                            col));
                    }
                    break;

                case "flex-flow":
                    if (CssPropertyCatalog.TryParseFlexFlowTokens(raw, out var flowDirTok, out _))
                    {
                        if (string.Equals(flowDirTok, "row", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(flowDirTok, "row-reverse", StringComparison.OrdinalIgnoreCase))
                            rb.FlexRow();
                        else if (string.Equals(flowDirTok, "column", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(flowDirTok, "column-reverse", StringComparison.OrdinalIgnoreCase))
                            rb.FlexColumn();
                    }
                    else RecordValueDiag("flex-flow", raw, d);
                    break;

                case "flex":
                    if (CssPropertyCatalog.TryParseFlexShorthandTokens(raw, out var flexGrowRaw, out _, out _) &&
                        TryEvaluateFloat(flexGrowRaw, in token, customTokenResolver, out var flexGrowNum))
                    {
                        rb.FlexGrow(flexGrowNum);
                    }
                    else RecordValueDiag("flex", raw, d);
                    break;

                case "width":
                    if (TryEvaluateLength(raw, in token, customTokenResolver, out var w)) rb.Width(w);
                    else RecordValueDiag("width", raw, d);
                    break;

                case "height":
                    if (TryEvaluateLength(raw, in token, customTokenResolver, out var h)) rb.Height(h);
                    else RecordValueDiag("height", raw, d);
                    break;

                case "gap":
                    {
                        var gapParts = SplitTopLevelWhitespace(raw);
                        if (gapParts.Count >= 1 && TryEvaluateLength(gapParts[0], in token, customTokenResolver, out var gap))
                            rb.Gap(gap);
                        else
                            RecordValueDiag("gap", raw, d);
                    }
                    break;

                case "flex-grow":
                    if (TryEvaluateFloat(raw, in token, customTokenResolver, out var grow)) rb.FlexGrow(grow);
                    else RecordValueDiag("flex-grow", raw, d);
                    break;

                case "padding":
                    if (TryEvaluateEdgeInsets(raw, in token, customTokenResolver, allowAutoAsZero: false, out var pad)) rb.Padding(pad);
                    else RecordValueDiag("padding", raw, d);
                    break;

                case "padding-top":
                    if (TryEvaluateLength(raw, in token, customTokenResolver, out var pt)) rb.PaddingTop(pt);
                    else RecordValueDiag("padding-top", raw, d);
                    break;

                case "padding-right":
                    if (TryEvaluateLength(raw, in token, customTokenResolver, out var pr)) rb.PaddingRight(pr);
                    else RecordValueDiag("padding-right", raw, d);
                    break;

                case "padding-bottom":
                    if (TryEvaluateLength(raw, in token, customTokenResolver, out var pb)) rb.PaddingBottom(pb);
                    else RecordValueDiag("padding-bottom", raw, d);
                    break;

                case "padding-left":
                    if (TryEvaluateLength(raw, in token, customTokenResolver, out var pl)) rb.PaddingLeft(pl);
                    else RecordValueDiag("padding-left", raw, d);
                    break;

                case "margin":
                    if (TryEvaluateEdgeInsets(raw, in token, customTokenResolver, allowAutoAsZero: true, out var margin)) rb.Margin(margin);
                    else RecordValueDiag("margin", raw, d);
                    break;

                case "margin-top":
                    if (TryEvaluateMarginSingleEdge(raw, in token, customTokenResolver, out var mt)) rb.MarginTop(mt);
                    else RecordValueDiag("margin-top", raw, d);
                    break;

                case "margin-right":
                    if (TryEvaluateMarginSingleEdge(raw, in token, customTokenResolver, out var mr)) rb.MarginRight(mr);
                    else RecordValueDiag("margin-right", raw, d);
                    break;

                case "margin-bottom":
                    if (TryEvaluateMarginSingleEdge(raw, in token, customTokenResolver, out var mb)) rb.MarginBottom(mb);
                    else RecordValueDiag("margin-bottom", raw, d);
                    break;

                case "margin-left":
                    if (TryEvaluateMarginSingleEdge(raw, in token, customTokenResolver, out var ml)) rb.MarginLeft(ml);
                    else RecordValueDiag("margin-left", raw, d);
                    break;

                case "border-radius":
                {
                    var rParts = CssPropertyCatalog.SplitTopLevelWhitespace(raw);
                    if (rParts.Count >= 2 && rParts.Count <= 4 &&
                        TryEvaluateFloat(rParts[0], in token, customTokenResolver, out var rtl) &&
                        TryEvaluateFloat(rParts[1], in token, customTokenResolver, out var rtr))
                    {
                        var rbr = rParts.Count >= 3 && TryEvaluateFloat(rParts[2], in token, customTokenResolver, out var r2) ? r2 : rtl;
                        var rbl = rParts.Count == 4 && TryEvaluateFloat(rParts[3], in token, customTokenResolver, out var r3) ? r3 : rtr;
                        rb.BorderRadius(rtl, rtr, rbr, rbl);
                    }
                    else if (TryEvaluateLength(raw, in token, customTokenResolver, out var radius)) rb.BorderRadius(radius);
                    else RecordValueDiag("border-radius", raw, d);
                    break;
                }
                case "border-top-left-radius":
                    if (TryEvaluateFloat(raw, in token, customTokenResolver, out var btlr)) rb.BorderTopLeftRadius(btlr);
                    else RecordValueDiag(prop, raw, d);
                    break;
                case "border-top-right-radius":
                    if (TryEvaluateFloat(raw, in token, customTokenResolver, out var btrr)) rb.BorderTopRightRadius(btrr);
                    else RecordValueDiag(prop, raw, d);
                    break;
                case "border-bottom-right-radius":
                    if (TryEvaluateFloat(raw, in token, customTokenResolver, out var bbrr)) rb.BorderBottomRightRadius(bbrr);
                    else RecordValueDiag(prop, raw, d);
                    break;
                case "border-bottom-left-radius":
                    if (TryEvaluateFloat(raw, in token, customTokenResolver, out var bblr)) rb.BorderBottomLeftRadius(bblr);
                    else RecordValueDiag(prop, raw, d);
                    break;
                case "font-style":
                    if (string.Equals(raw, "italic", StringComparison.OrdinalIgnoreCase) || string.Equals(raw, "oblique", StringComparison.OrdinalIgnoreCase)) rb.FontStyle(CssFontStyle.Italic);
                    else if (string.Equals(raw, "normal", StringComparison.OrdinalIgnoreCase)) rb.FontStyle(CssFontStyle.Normal);
                    else RecordValueDiag(prop, raw, d);
                    break;
                case "text-decoration":
                case "text-decoration-line":
                {
                    var parts = CssPropertyCatalog.SplitTopLevelWhitespace(raw);
                    var mask = CssTextDecorationLine.None;
                    for (var pi = 0; pi < parts.Count; pi++)
                    {
                        var t = parts[pi].ToLowerInvariant();
                        if (t == "underline") mask |= CssTextDecorationLine.Underline;
                        else if (t == "overline") mask |= CssTextDecorationLine.Overline;
                        else if (t == "line-through") mask |= CssTextDecorationLine.LineThrough;
                        else if (TryEvaluateColor(parts[pi], in token, customTokenResolver, out var tdCol)) rb.TextDecorationColor(tdCol);
                    }
                    rb.TextDecoration(mask);
                    break;
                }
                case "text-decoration-color":
                    if (TryEvaluateColor(raw, in token, customTokenResolver, out var decCol)) rb.TextDecorationColor(decCol);
                    else RecordValueDiag(prop, raw, d);
                    break;
                case "text-transform":
                    if (raw.Equals("uppercase", StringComparison.OrdinalIgnoreCase)) rb.TextTransform(CssTextTransform.Uppercase);
                    else if (raw.Equals("lowercase", StringComparison.OrdinalIgnoreCase)) rb.TextTransform(CssTextTransform.Lowercase);
                    else if (raw.Equals("capitalize", StringComparison.OrdinalIgnoreCase)) rb.TextTransform(CssTextTransform.Capitalize);
                    else if (raw.Equals("none", StringComparison.OrdinalIgnoreCase)) rb.TextTransform(CssTextTransform.None);
                    else RecordValueDiag(prop, raw, d);
                    break;
                case "letter-spacing":
                    if (raw.Equals("normal", StringComparison.OrdinalIgnoreCase)) rb.LetterSpacing(0f);
                    else if (TryEvaluateFloat(raw, in token, customTokenResolver, out var ls)) rb.LetterSpacing(ls);
                    else RecordValueDiag(prop, raw, d);
                    break;
                case "word-break":
                    if (raw.Equals("break-all", StringComparison.OrdinalIgnoreCase)) rb.WordBreak(CssWordBreak.BreakAll);
                    else if (raw.Equals("keep-all", StringComparison.OrdinalIgnoreCase)) rb.WordBreak(CssWordBreak.KeepAll);
                    else if (raw.Equals("normal", StringComparison.OrdinalIgnoreCase)) rb.WordBreak(CssWordBreak.Normal);
                    else RecordValueDiag(prop, raw, d);
                    break;
                case "overflow-wrap":
                case "word-wrap":
                    if (raw.Equals("break-word", StringComparison.OrdinalIgnoreCase)) rb.OverflowWrap(CssOverflowWrap.BreakWord);
                    else if (raw.Equals("anywhere", StringComparison.OrdinalIgnoreCase)) rb.OverflowWrap(CssOverflowWrap.Anywhere);
                    else if (raw.Equals("normal", StringComparison.OrdinalIgnoreCase)) rb.OverflowWrap(CssOverflowWrap.Normal);
                    else RecordValueDiag(prop, raw, d);
                    break;
                case "visibility":
                    if (raw.Equals("hidden", StringComparison.OrdinalIgnoreCase) || raw.Equals("collapse", StringComparison.OrdinalIgnoreCase)) rb.Visibility(CssVisibility.Hidden);
                    else if (raw.Equals("visible", StringComparison.OrdinalIgnoreCase)) rb.Visibility(CssVisibility.Visible);
                    else RecordValueDiag(prop, raw, d);
                    break;
                case "pointer-events":
                    if (raw.Equals("none", StringComparison.OrdinalIgnoreCase)) rb.PointerEvents(CssPointerEvents.None);
                    else if (raw.Equals("auto", StringComparison.OrdinalIgnoreCase)) rb.PointerEvents(CssPointerEvents.Auto);
                    else RecordValueDiag(prop, raw, d);
                    break;
                case "cursor":
                    if (Enum.TryParse<CssCursor>(raw.Replace("-", string.Empty), ignoreCase: true, out var curVal)) rb.Cursor(curVal);
                    else RecordValueDiag(prop, raw, d);
                    break;
                case "outline":
                    if (CssPropertyCatalog.TryParseBorderShorthandTokens(raw, out var owTok, out var ocTok, out var osName, out _))
                    {
                        if (owTok != null && TryEvaluateFloat(owTok, in token, customTokenResolver, out var owPx)) rb.OutlineWidth(owPx);
                        if (osName != null && TryMapBorderStyle(osName, out var osVal)) rb.OutlineStyle(osVal);
                        if (ocTok != null && TryEvaluateColor(ocTok, in token, customTokenResolver, out var ocVal)) rb.OutlineColor(ocVal);
                    }
                    else RecordValueDiag(prop, raw, d);
                    break;
                case "outline-width":
                    if (TryEvaluateFloat(raw, in token, customTokenResolver, out var olw)) rb.OutlineWidth(olw);
                    else RecordValueDiag(prop, raw, d);
                    break;
                case "outline-style":
                    if (TryMapBorderStyle(raw, out var ols)) rb.OutlineStyle(ols);
                    else RecordValueDiag(prop, raw, d);
                    break;
                case "outline-color":
                    if (TryEvaluateColor(raw, in token, customTokenResolver, out var olc)) rb.OutlineColor(olc);
                    else RecordValueDiag(prop, raw, d);
                    break;
                case "outline-offset":
                    if (TryEvaluateFloat(raw, in token, customTokenResolver, out var olo)) rb.OutlineOffset(olo);
                    else RecordValueDiag(prop, raw, d);
                    break;

                case "font-size":
                    if (TryEvaluateLength(raw, in token, customTokenResolver, out var fontSize)) rb.FontSize(fontSize);
                    else RecordValueDiag("font-size", raw, d);
                    break;

                case "font-weight":
                    if (TryEvaluateFontWeight(raw, in token, customTokenResolver, out var fontWeight)) rb.FontWeight(fontWeight);
                    else RecordValueDiag("font-weight", raw, d);
                    break;

                case "line-height":
                    if (TryEvaluateLineHeight(raw, in token, customTokenResolver, out var lineHeight)) rb.LineHeight(lineHeight);
                    else RecordValueDiag("line-height", raw, d);
                    break;

                case "font-family":
                    if (TryEvaluateFontFamily(raw, out var fontFamily)) rb.FontFamily(fontFamily);
                    else RecordValueDiag("font-family", raw, d);
                    break;

                case "text-align":
                    if (TryMapTextAlign(raw, out var ta)) rb.TextAlign(ta);
                    else RecordValueDiag("text-align", raw, d);
                    break;

                case "white-space":
                    if (TryMapWhiteSpace(raw, out var ws)) rb.WhiteSpace(ws);
                    else RecordValueDiag("white-space", raw, d);
                    break;

                case "text-overflow":
                    if (TryMapTextOverflow(raw, out var tov)) rb.TextOverflow(tov);
                    else RecordValueDiag("text-overflow", raw, d);
                    break;

                case "direction":
                    if (string.Equals(raw, "ltr", StringComparison.OrdinalIgnoreCase)) rb.DirectionLtr();
                    else if (string.Equals(raw, "rtl", StringComparison.OrdinalIgnoreCase)) rb.DirectionRtl();
                    else RecordValueDiag("direction", raw, d);
                    break;

                case "opacity":
                    if (TryEvaluateFloat(raw, in token, customTokenResolver, out var opacity)) rb.Opacity(opacity);
                    else RecordValueDiag("opacity", raw, d);
                    break;

                case "background":
                    if (string.Equals(raw, "none", StringComparison.OrdinalIgnoreCase))
                        rb.Background(new ColorRgba(0, 0, 0, 0));
                    else if (CssValueParser.IsCurrentColor(raw))
                        rb.BackgroundCurrentColor();
                    else if (CssPropertyCatalog.IsGradientFunction(raw))
                    {
                        if (TryEvaluateGradient(raw, in token, customTokenResolver, out var gradCss)) rb.BackgroundGradient(gradCss);
                        else RecordValueDiag("background gradient", raw, d);
                    }
                    else if (TryEvaluateColor(raw, in token, customTokenResolver, out var bg)) rb.Background(bg);
                    else RecordValueDiag("background color", raw, d);
                    break;

                case "background-color":
                    if (CssValueParser.IsCurrentColor(raw)) rb.BackgroundCurrentColor();
                    else if (TryEvaluateColor(raw, in token, customTokenResolver, out var bgc)) rb.Background(bgc);
                    else RecordValueDiag("background color", raw, d);
                    break;

                case "background-image":
                    if (string.Equals(raw, "none", StringComparison.OrdinalIgnoreCase)) rb.BackgroundGradient(null);
                    else if (TryEvaluateGradient(raw, in token, customTokenResolver, out var bgImgGrad)) rb.BackgroundGradient(bgImgGrad);
                    else RecordValueDiag("background-image", raw, d);
                    break;

                case "border-color":
                    if (CssValueParser.IsCurrentColor(raw)) rb.BorderColorCurrentColor();
                    else if (TryEvaluateColor(raw, in token, customTokenResolver, out var bc)) rb.BorderColor(bc);
                    else RecordValueDiag("border-color", raw, d);
                    break;

                case "border-top-color":
                    if (CssValueParser.IsCurrentColor(raw)) rb.BorderTopColorCurrentColor();
                    else if (TryEvaluateColor(raw, in token, customTokenResolver, out var btc)) rb.BorderTopColor(btc);
                    else RecordValueDiag("border-top-color", raw, d);
                    break;

                case "border-right-color":
                    if (CssValueParser.IsCurrentColor(raw)) rb.BorderRightColorCurrentColor();
                    else if (TryEvaluateColor(raw, in token, customTokenResolver, out var brc)) rb.BorderRightColor(brc);
                    else RecordValueDiag("border-right-color", raw, d);
                    break;

                case "border-bottom-color":
                    if (CssValueParser.IsCurrentColor(raw)) rb.BorderBottomColorCurrentColor();
                    else if (TryEvaluateColor(raw, in token, customTokenResolver, out var bbc)) rb.BorderBottomColor(bbc);
                    else RecordValueDiag("border-bottom-color", raw, d);
                    break;

                case "border-left-color":
                    if (CssValueParser.IsCurrentColor(raw)) rb.BorderLeftColorCurrentColor();
                    else if (TryEvaluateColor(raw, in token, customTokenResolver, out var blc)) rb.BorderLeftColor(blc);
                    else RecordValueDiag("border-left-color", raw, d);
                    break;

                case "border-width":
                    if (TryEvaluateEdgeInsets(raw, in token, customTokenResolver, allowAutoAsZero: false, out var bwInsets)) rb.BorderWidth(bwInsets);
                    else RecordValueDiag("border-width", raw, d);
                    break;

                case "border-top-width":
                    if (TryEvaluateBorderWidthToken(raw, in token, customTokenResolver, out var btw)) rb.BorderTopWidth(btw);
                    else RecordValueDiag("border-top-width", raw, d);
                    break;

                case "border-right-width":
                    if (TryEvaluateBorderWidthToken(raw, in token, customTokenResolver, out var brw)) rb.BorderRightWidth(brw);
                    else RecordValueDiag("border-right-width", raw, d);
                    break;

                case "border-bottom-width":
                    if (TryEvaluateBorderWidthToken(raw, in token, customTokenResolver, out var bbw)) rb.BorderBottomWidth(bbw);
                    else RecordValueDiag("border-bottom-width", raw, d);
                    break;

                case "border-left-width":
                    if (TryEvaluateBorderWidthToken(raw, in token, customTokenResolver, out var blw)) rb.BorderLeftWidth(blw);
                    else RecordValueDiag("border-left-width", raw, d);
                    break;

                case "border-style":
                    {
                        var bsParts = CssPropertyCatalog.SplitTopLevelWhitespace(raw);
                        if (bsParts.Count == 1 && TryMapBorderStyle(bsParts[0], out var bsAll))
                        {
                            rb.BorderStyle(bsAll);
                        }
                        else if (bsParts.Count >= 2 && bsParts.Count <= 4)
                        {
                            CssBorderStyle s0 = CssBorderStyle.Solid, s1 = CssBorderStyle.Solid, s2 = CssBorderStyle.Solid, s3 = CssBorderStyle.Solid;
                            var ok = TryMapBorderStyle(bsParts[0], out s0)
                                && TryMapBorderStyle(bsParts[1], out s1)
                                && (bsParts.Count < 3 || TryMapBorderStyle(bsParts[2], out s2))
                                && (bsParts.Count < 4 || TryMapBorderStyle(bsParts[3], out s3));
                            if (ok)
                            {
                                var sb = bsParts.Count >= 3 ? s2 : s0;
                                var sl = bsParts.Count == 4 ? s3 : s1;
                                rb.BorderTopStyle(s0).BorderRightStyle(s1).BorderBottomStyle(sb).BorderLeftStyle(sl);
                            }
                            else RecordValueDiag("border-style", raw, d);
                        }
                        else RecordValueDiag("border-style", raw, d);
                    }
                    break;

                case "border-top-style":
                    if (TryMapBorderStyle(raw, out var bts)) rb.BorderTopStyle(bts);
                    else RecordValueDiag("border-top-style", raw, d);
                    break;

                case "border-right-style":
                    if (TryMapBorderStyle(raw, out var brs)) rb.BorderRightStyle(brs);
                    else RecordValueDiag("border-right-style", raw, d);
                    break;

                case "border-bottom-style":
                    if (TryMapBorderStyle(raw, out var bbs)) rb.BorderBottomStyle(bbs);
                    else RecordValueDiag("border-bottom-style", raw, d);
                    break;

                case "border-left-style":
                    if (TryMapBorderStyle(raw, out var bls)) rb.BorderLeftStyle(bls);
                    else RecordValueDiag("border-left-style", raw, d);
                    break;

                case "border":
                    if (!ApplyBorderShorthand(rb, side: 0, raw, in token, customTokenResolver))
                        RecordValueDiag("border shorthand", raw, d);
                    break;

                case "border-top":
                    if (!ApplyBorderShorthand(rb, side: 1, raw, in token, customTokenResolver))
                        RecordValueDiag("border-top", raw, d);
                    break;

                case "border-right":
                    if (!ApplyBorderShorthand(rb, side: 2, raw, in token, customTokenResolver))
                        RecordValueDiag("border-right", raw, d);
                    break;

                case "border-bottom":
                    if (!ApplyBorderShorthand(rb, side: 3, raw, in token, customTokenResolver))
                        RecordValueDiag("border-bottom", raw, d);
                    break;

                case "border-left":
                    if (!ApplyBorderShorthand(rb, side: 4, raw, in token, customTokenResolver))
                        RecordValueDiag("border-left", raw, d);
                    break;

                case "color":
                    if (TryEvaluateColor(raw, in token, customTokenResolver, out var fg)) rb.Color(fg);
                    else RecordValueDiag("color", raw, d);
                    break;

                case "text-shadow":
                    if (TextShadowToken.TryParse(raw, out var tsToken)) rb.TextShadow(tsToken);
                    else RecordValueDiag("text-shadow", raw, d);
                    break;

                case "box-shadow":
                    if (TryEvaluateBoxShadow(raw, in token, customTokenResolver, out var shadow)) rb.BoxShadow(shadow);
                    else RecordValueDiag("box-shadow", raw, d);
                    break;

                case "transform":
                    if (CssTransformParser.TryParse(raw, out var tr))
                    {
                        rb.Translate(tr.TranslateX, tr.TranslateY).Scale(tr.ScaleX, tr.ScaleY).Rotate(tr.RotationDeg).Skew(tr.SkewXDeg, tr.SkewYDeg);
                        if (tr.HasCustomMatrix) rb.TransformMatrix(tr.M11, tr.M12, tr.M21, tr.M22);
                    }
                    else RecordValueDiag("transform", raw, d);
                    break;

                case "transform-origin":
                    if (CssTransformParser.TryParseOrigin(raw, out var ox, out var oy)) rb.TransformOrigin(ox, oy);
                    else RecordValueDiag("transform-origin", raw, d);
                    break;

                case "transition":
                    if (CssTransitionParser.TryParseList(raw, out var transSpecs)) rb.Transition(transSpecs);
                    else RecordValueDiag("transition", raw, d);
                    break;

                case "transition-property":
                    if (TryEvaluateAnimatablePropertyList(raw, out var tp)) rb.TransitionProperty(tp);
                    else RecordValueDiag("transition-property", raw, d);
                    break;

                case "transition-duration":
                    if (CssTransitionParser.TryParseTimeMs(raw, out var tdMs) && tdMs >= 0f) rb.TransitionDuration(tdMs);
                    else RecordValueDiag("transition-duration", raw, d);
                    break;

                case "transition-timing-function":
                    if (CssEasing.TryParse(raw, out var te)) rb.TransitionTimingFunction(te);
                    else RecordValueDiag("transition-timing-function", raw, d);
                    break;

                case "transition-delay":
                    if (CssTransitionParser.TryParseTimeMs(raw, out var tdelMs)) rb.TransitionDelay(tdelMs);
                    else RecordValueDiag("transition-delay", raw, d);
                    break;

                case "animation":
                    if (CssAnimationParser.TryParse(raw, out var animSpec))
                    {
                        if (animSpec.HasValue) rb.Animation(animSpec.Value);
                        else rb.AnimationName(null);
                    }
                    else RecordValueDiag("animation", raw, d);
                    break;

                case "animation-name":
                    rb.AnimationName(string.Equals(raw, "none", StringComparison.OrdinalIgnoreCase) ? null : raw);
                    break;

                case "animation-duration":
                    if (CssTransitionParser.TryParseTimeMs(raw, out var adMs) && adMs >= 0f) rb.AnimationDuration(adMs);
                    else RecordValueDiag("animation-duration", raw, d);
                    break;

                case "animation-timing-function":
                    if (CssEasing.TryParse(raw, out var ae)) rb.AnimationTimingFunction(ae);
                    else RecordValueDiag("animation-timing-function", raw, d);
                    break;

                case "animation-delay":
                    if (CssTransitionParser.TryParseTimeMs(raw, out var adelMs)) rb.AnimationDelay(adelMs);
                    else RecordValueDiag("animation-delay", raw, d);
                    break;

                case "animation-iteration-count":
                    if (CssAnimationParser.TryParseIterationCount(raw, out var aic)) rb.AnimationIterationCount(aic);
                    else RecordValueDiag("animation-iteration-count", raw, d);
                    break;

                case "animation-direction":
                    if (CssAnimationParser.TryParseDirection(raw, out var adir)) rb.AnimationDirection(adir);
                    else RecordValueDiag("animation-direction", raw, d);
                    break;

                case "animation-fill-mode":
                    if (CssAnimationParser.TryParseFillMode(raw, out var afm)) rb.AnimationFillMode(afm);
                    else RecordValueDiag("animation-fill-mode", raw, d);
                    break;

                case "animation-play-state":
                    if (CssAnimationParser.TryParsePlayState(raw, out var aps)) rb.AnimationPlayState(aps);
                    else RecordValueDiag("animation-play-state", raw, d);
                    break;

                case "justify-content":
                    if (string.Equals(raw, "flex-start", StringComparison.OrdinalIgnoreCase) || string.Equals(raw, "start", StringComparison.OrdinalIgnoreCase))
                        rb.JustifyContent(0);
                    else if (string.Equals(raw, "center", StringComparison.OrdinalIgnoreCase)) rb.JustifyCenter();
                    else if (string.Equals(raw, "flex-end", StringComparison.OrdinalIgnoreCase) || string.Equals(raw, "end", StringComparison.OrdinalIgnoreCase))
                        rb.JustifyContent(2);
                    else if (string.Equals(raw, "space-between", StringComparison.OrdinalIgnoreCase)) rb.JustifyContent(3);
                    else if (string.Equals(raw, "space-around", StringComparison.OrdinalIgnoreCase)) rb.JustifyContent(4);
                    else if (string.Equals(raw, "space-evenly", StringComparison.OrdinalIgnoreCase)) rb.JustifyContent(5);
                    break;

                case "align-items":
                    if (string.Equals(raw, "stretch", StringComparison.OrdinalIgnoreCase)) rb.AlignItems(0);
                    else if (string.Equals(raw, "flex-start", StringComparison.OrdinalIgnoreCase) || string.Equals(raw, "start", StringComparison.OrdinalIgnoreCase))
                        rb.AlignItems(1);
                    else if (string.Equals(raw, "center", StringComparison.OrdinalIgnoreCase)) rb.AlignCenter();
                    else if (string.Equals(raw, "flex-end", StringComparison.OrdinalIgnoreCase) || string.Equals(raw, "end", StringComparison.OrdinalIgnoreCase))
                        rb.AlignItems(3);
                    break;
            }
        }

        return noFatalTokenError;
    }

    private static bool TryEvaluateAnimatablePropertyList(string raw, out AnimatableProperty combined)
    {
        combined = AnimatableProperty.None;
        var parts = CssPropertyCatalog.SplitTopLevelCommas(raw);
        if (parts.Count == 0) return false;
        for (var i = 0; i < parts.Count; i++)
        {
            if (!AnimatableProperties.TryParse(parts[i], out var p)) return false;
            combined |= p;
        }
        return true;
    }

    private static KeyframeAnimation? EvaluateKeyframesRule(
        WowCssKeyframesRule rule,
        in AliasToken token,
        IHotReloadTokenResolver? customTokenResolver)
    {
        if (string.IsNullOrWhiteSpace(rule.Name) || rule.Stops.Count == 0) return null;
        var stops = new KeyframeStop[rule.Stops.Count];
        for (var i = 0; i < rule.Stops.Count; i++)
        {
            var src = rule.Stops[i];
            var stop = new KeyframeStop(src.Offset);
            for (var d = 0; d < src.Declarations.Count; d++)
            {
                var decl = src.Declarations[d];
                var p = decl.Property.Trim().ToLowerInvariant();
                var v = decl.RawValue.Trim();
                switch (p)
                {
                    case "opacity": if (TryEvaluateFloat(v, in token, customTokenResolver, out var op)) stop = stop with { Opacity = op }; break;
                    case "background":
                    case "background-color": if (TryEvaluateColor(v, in token, customTokenResolver, out var bg)) stop = stop with { Background = bg }; break;
                    case "color": if (TryEvaluateColor(v, in token, customTokenResolver, out var fg)) stop = stop with { Color = fg }; break;
                    case "border-color": if (TryEvaluateColor(v, in token, customTokenResolver, out var bc)) stop = stop with { BorderColor = bc }; break;
                    case "border-radius": if (TryEvaluateFloat(v, in token, customTokenResolver, out var br)) stop = stop with { BorderRadius = br }; break;
                    case "width": if (TryEvaluateFloat(v, in token, customTokenResolver, out var w)) stop = stop with { Width = w }; break;
                    case "height": if (TryEvaluateFloat(v, in token, customTokenResolver, out var h)) stop = stop with { Height = h }; break;
                    case "font-size": if (TryEvaluateFloat(v, in token, customTokenResolver, out var fs)) stop = stop with { FontSize = fs }; break;
                    case "animation-timing-function": if (CssEasing.TryParse(v, out var ke)) stop = stop with { Easing = ke }; break;
                    case "transform":
                        if (CssTransformParser.TryParse(v, out var tr))
                        {
                            var isNone = string.Equals(v, "none", StringComparison.OrdinalIgnoreCase);
                            if (tr.TranslateX != 0f || isNone) stop = stop with { TranslateX = tr.TranslateX };
                            if (tr.TranslateY != 0f || isNone) stop = stop with { TranslateY = tr.TranslateY };
                            if (tr.ScaleX != 1f || isNone) stop = stop with { ScaleX = tr.ScaleX };
                            if (tr.ScaleY != 1f || isNone) stop = stop with { ScaleY = tr.ScaleY };
                            if (tr.RotationDeg != 0f || isNone) stop = stop with { RotationDeg = tr.RotationDeg };
                        }
                        break;
                }
            }
            stops[i] = stop;
        }
        return new KeyframeAnimation(rule.Name, stops);
    }

    private static bool TryEvaluateLineHeight(
        string raw,
        in AliasToken token,
        IHotReloadTokenResolver? customTokenResolver,
        out float lineHeight)
    {
        if (CssValueParser.TryParseLineHeight(raw, out lineHeight, out _))
        {
            return true;
        }
        return TryEvaluateFloat(raw, in token, customTokenResolver, out lineHeight);
    }

    private static bool TryEvaluateBorderWidthToken(
        string raw,
        in AliasToken token,
        IHotReloadTokenResolver? customTokenResolver,
        out CssLength width)
    {
        var t = raw.Trim();
        if (string.Equals(t, "thin", StringComparison.OrdinalIgnoreCase)) { width = CssLength.Px(1f); return true; }
        if (string.Equals(t, "medium", StringComparison.OrdinalIgnoreCase)) { width = CssLength.Px(2f); return true; }
        if (string.Equals(t, "thick", StringComparison.OrdinalIgnoreCase)) { width = CssLength.Px(4f); return true; }
        return TryEvaluateLength(t, in token, customTokenResolver, out width);
    }

    private static bool TryMapTextAlign(string raw, out CssTextAlign align)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "left": align = CssTextAlign.Left; return true;
            case "center": align = CssTextAlign.Center; return true;
            case "right": align = CssTextAlign.Right; return true;
            case "start": align = CssTextAlign.Start; return true;
            case "end": align = CssTextAlign.End; return true;
            case "justify": align = CssTextAlign.Justify; return true;
            default: align = CssTextAlign.Unset; return false;
        }
    }

    private static bool TryMapWhiteSpace(string raw, out CssWhiteSpace mode)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "normal": mode = CssWhiteSpace.Normal; return true;
            case "nowrap": mode = CssWhiteSpace.NoWrap; return true;
            case "pre": mode = CssWhiteSpace.Pre; return true;
            case "pre-wrap": mode = CssWhiteSpace.PreWrap; return true;
            case "pre-line": mode = CssWhiteSpace.PreLine; return true;
            default: mode = CssWhiteSpace.Normal; return false;
        }
    }

    private static bool TryMapTextOverflow(string raw, out CssTextOverflow mode)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "clip": mode = CssTextOverflow.Clip; return true;
            case "ellipsis": mode = CssTextOverflow.Ellipsis; return true;
            default: mode = CssTextOverflow.Clip; return false;
        }
    }

    private static bool TryMapBorderStyle(string raw, out CssBorderStyle style)
    {
        if (CssPropertyCatalog.TryMapBorderStyleName(raw, out var name))
        {
            style = name switch
            {
                "Dashed" => CssBorderStyle.Dashed,
                "Dotted" => CssBorderStyle.Dotted,
                "Double" => CssBorderStyle.Double,
                "None" => CssBorderStyle.None,
                _ => CssBorderStyle.Solid
            };
            return true;
        }
        style = CssBorderStyle.Solid;
        return false;
    }

    private static bool TryEvaluateGradient(
        string raw,
        in AliasToken token,
        IHotReloadTokenResolver? customTokenResolver,
        out string resolvedCss)
    {
        resolvedCss = string.Empty;
        var trimmed = raw.Trim();
        if (!CssPropertyCatalog.IsGradientFunction(trimmed))
        {
            return false;
        }

        // Interpolate any {token.*} expressions embedded inside linear-gradient(...) / radial-gradient(...)
        if (!trimmed.Contains('{', StringComparison.Ordinal))
        {
            resolvedCss = trimmed;
            return true;
        }

        var sb = new System.Text.StringBuilder(trimmed.Length);
        var i = 0;
        while (i < trimmed.Length)
        {
            if (trimmed[i] == '{')
            {
                var start = i;
                var end = i;
                var depth = 0;
                var quote = '\0';
                while (end < trimmed.Length)
                {
                    var ch = trimmed[end];
                    if (quote != '\0')
                    {
                        if (ch == '\\' && end + 1 < trimmed.Length) { end += 2; continue; }
                        if (ch == quote) quote = '\0';
                    }
                    else if (ch is '"' or '\'') quote = ch;
                    else if (ch == '{') depth++;
                    else if (ch == '}')
                    {
                        depth--;
                        if (depth == 0) { end++; break; }
                    }
                    end++;
                }
                if (depth != 0)
                {
                    return false;
                }
                var braceExpr = trimmed.Substring(start, end - start);
                if (TryEvaluateColor(braceExpr, in token, customTokenResolver, out var col))
                {
                    sb.Append(CssValueFormatter.FormatColor(col));
                }
                else if (TryEvaluateFloat(braceExpr, in token, customTokenResolver, out var num))
                {
                    sb.Append(num.ToString(CultureInfo.InvariantCulture));
                }
                else
                {
                    return false;
                }
                i = end;
                continue;
            }
            sb.Append(trimmed[i]);
            i++;
        }

        resolvedCss = sb.ToString();
        return true;
    }

    private static bool ApplyBorderShorthand(
        StyleSheetBuilder.RuleBuilder rb,
        int side,
        string raw,
        in AliasToken token,
        IHotReloadTokenResolver? customTokenResolver)
    {
        if (!CssPropertyCatalog.TryParseBorderShorthandTokens(raw, out var widthTok, out var colorTok, out var styleName, out var isNoneOrHidden))
        {
            return false;
        }

        var hasWidth = false;
        CssLength widthVal = CssLength.Zero;
        if (widthTok != null)
        {
            if (!TryEvaluateBorderWidthToken(widthTok, in token, customTokenResolver, out widthVal))
            {
                return false;
            }
            hasWidth = true;
        }

        var hasColor = false;
        var colorIsCurrent = false;
        ColorRgba colorVal = default;
        if (colorTok != null)
        {
            if (CssValueParser.IsCurrentColor(colorTok))
            {
                colorIsCurrent = true;
            }
            else if (TryEvaluateColor(colorTok, in token, customTokenResolver, out colorVal))
            {
                hasColor = true;
            }
            else
            {
                return false;
            }
        }
        else if (isNoneOrHidden && side == 0 && string.Equals(raw.Trim(), "none", StringComparison.OrdinalIgnoreCase))
        {
            colorVal = new ColorRgba(0, 0, 0, 0);
            hasColor = true;
        }

        var styleVal = CssBorderStyle.Solid;
        var hasStyle = styleName != null && TryMapBorderStyle(styleName, out styleVal);

        switch (side)
        {
            case 0:
                if (hasWidth) rb.BorderWidth(widthVal);
                if (colorIsCurrent) rb.BorderColorCurrentColor();
                else if (hasColor) rb.BorderColor(colorVal);
                if (hasStyle) rb.BorderStyle(styleVal);
                return true;
            case 1:
                if (hasWidth) rb.BorderTopWidth(widthVal);
                if (colorIsCurrent) rb.BorderTopColorCurrentColor();
                else if (hasColor) rb.BorderTopColor(colorVal);
                if (hasStyle) rb.BorderTopStyle(styleVal);
                return true;
            case 2:
                if (hasWidth) rb.BorderRightWidth(widthVal);
                if (colorIsCurrent) rb.BorderRightColorCurrentColor();
                else if (hasColor) rb.BorderRightColor(colorVal);
                if (hasStyle) rb.BorderRightStyle(styleVal);
                return true;
            case 3:
                if (hasWidth) rb.BorderBottomWidth(widthVal);
                if (colorIsCurrent) rb.BorderBottomColorCurrentColor();
                else if (hasColor) rb.BorderBottomColor(colorVal);
                if (hasStyle) rb.BorderBottomStyle(styleVal);
                return true;
            case 4:
                if (hasWidth) rb.BorderLeftWidth(widthVal);
                if (colorIsCurrent) rb.BorderLeftColorCurrentColor();
                else if (hasColor) rb.BorderLeftColor(colorVal);
                if (hasStyle) rb.BorderLeftStyle(styleVal);
                return true;
            default:
                return false;
        }
    }

    private static bool TryEvaluateMarginSingleEdge(
        string raw,
        in AliasToken token,
        IHotReloadTokenResolver? customTokenResolver,
        out CssLength length)
    {
        if (string.Equals(raw.Trim(), "auto", StringComparison.OrdinalIgnoreCase))
        {
            length = CssLength.Zero;
            return true;
        }
        return TryEvaluateLength(raw, in token, customTokenResolver, out length);
    }

    private static bool TryEvaluateLength(
        string raw,
        in AliasToken token,
        IHotReloadTokenResolver? customTokenResolver,
        out CssLength length)
    {
        var trimmed = raw.Trim();
        if (TryEvaluateFloat(trimmed, in token, customTokenResolver, out var px))
        {
            length = CssLength.Px(px);
            return true;
        }
        return CssLength.TryParse(trimmed, out length);
    }

    private static bool TryEvaluateEdgeInsets(
        string raw,
        in AliasToken token,
        IHotReloadTokenResolver? customTokenResolver,
        bool allowAutoAsZero,
        out CssEdgeInsets insets)
    {
        static bool EvalEdge(
            string part,
            in AliasToken tok,
            IHotReloadTokenResolver? resolver,
            bool autoAsZero,
            out CssLength l)
        {
            if (autoAsZero && string.Equals(part.Trim(), "auto", StringComparison.OrdinalIgnoreCase))
            {
                l = CssLength.Zero;
                return true;
            }
            return TryEvaluateLength(part, in tok, resolver, out l);
        }

        var parts = SplitTopLevelWhitespace(raw.Trim());
        if (parts.Count == 1 && EvalEdge(parts[0], in token, customTokenResolver, allowAutoAsZero, out var all))
        {
            insets = CssEdgeInsets.All(all);
            return true;
        }
        if (parts.Count == 2 &&
            EvalEdge(parts[0], in token, customTokenResolver, allowAutoAsZero, out var v) &&
            EvalEdge(parts[1], in token, customTokenResolver, allowAutoAsZero, out var h))
        {
            insets = CssEdgeInsets.Symmetric(v, h);
            return true;
        }
        if (parts.Count == 3 &&
            EvalEdge(parts[0], in token, customTokenResolver, allowAutoAsZero, out var t3) &&
            EvalEdge(parts[1], in token, customTokenResolver, allowAutoAsZero, out var h3) &&
            EvalEdge(parts[2], in token, customTokenResolver, allowAutoAsZero, out var b3))
        {
            insets = new CssEdgeInsets(t3, h3, b3, h3);
            return true;
        }
        if (parts.Count == 4 &&
            EvalEdge(parts[0], in token, customTokenResolver, allowAutoAsZero, out var t4) &&
            EvalEdge(parts[1], in token, customTokenResolver, allowAutoAsZero, out var r4) &&
            EvalEdge(parts[2], in token, customTokenResolver, allowAutoAsZero, out var b4) &&
            EvalEdge(parts[3], in token, customTokenResolver, allowAutoAsZero, out var l4))
        {
            insets = new CssEdgeInsets(t4, r4, b4, l4);
            return true;
        }
        insets = default;
        return false;
    }

    /// <summary>Evaluates a CSS <c>box-shadow</c> declaration (<c>none</c>, 1-3 shadow layers, or <c>{token.BoxShadow*}</c>).</summary>
    public static bool TryEvaluateBoxShadow(
        string raw,
        in AliasToken token,
        IHotReloadTokenResolver? customTokenResolver,
        out BoxShadowToken shadow)
    {
        shadow = BoxShadowToken.None;
        var trimmed = raw.Trim();
        if (trimmed.Length == 0) return false;
        if (string.Equals(trimmed, "none", StringComparison.OrdinalIgnoreCase))
        {
            shadow = BoxShadowToken.None;
            return true;
        }

        if (trimmed.StartsWith('{') && trimmed.EndsWith('}'))
        {
            var expr = trimmed.Substring(1, trimmed.Length - 2).Trim();
            if (TryResolveTokenBoxShadow(expr, in token, out shadow))
            {
                return true;
            }
            if (customTokenResolver is not null && customTokenResolver.TryResolveBoxShadow(expr, out shadow))
            {
                return true;
            }
            return false;
        }

        var rawLayers = CssPropertyCatalog.SplitTopLevelCommas(trimmed);
        if (rawLayers.Count == 0 || rawLayers.Count > 3) return false;

        BoxShadowLayer l1 = default, l2 = default, l3 = default;
        for (var i = 0; i < rawLayers.Count; i++)
        {
            if (!TryParseBoxShadowLayer(rawLayers[i], in token, customTokenResolver, out var layer))
            {
                return false;
            }
            if (i == 0) l1 = layer;
            else if (i == 1) l2 = layer;
            else l3 = layer;
        }

        shadow = new BoxShadowToken(l1, l2, l3, (byte)rawLayers.Count);
        return true;
    }

    private static bool TryParseBoxShadowLayer(
        string rawLayer,
        in AliasToken token,
        IHotReloadTokenResolver? customTokenResolver,
        out BoxShadowLayer layer)
    {
        layer = default;
        var parts = SplitTopLevelWhitespace(rawLayer.Trim());
        if (parts.Count < 2) return false;

        var inset = false;
        ColorRgba? color = null;
        var lengths = new List<float>(4);

        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            if (string.Equals(part, "inset", StringComparison.OrdinalIgnoreCase))
            {
                inset = true;
            }
            else if (TryEvaluateFloat(part, in token, customTokenResolver, out var lenVal))
            {
                lengths.Add(lenVal);
            }
            else if (TryEvaluateColor(part, in token, customTokenResolver, out var colVal))
            {
                color = colVal;
            }
            else
            {
                return false;
            }
        }

        if (lengths.Count is < 2 or > 4) return false;
        var blur = lengths.Count >= 3 ? MathF.Max(0f, lengths[2]) : 0f;
        var spread = lengths.Count >= 4 ? lengths[3] : 0f;
        layer = new BoxShadowLayer(
            lengths[0],
            lengths[1],
            blur,
            spread,
            color ?? new ColorRgba(0, 0, 0, 51),
            inset);
        return true;
    }

    private static List<string> SplitTopLevelWhitespace(string raw)
    {
        var result = new List<string>(4);
        var parenDepth = 0;
        var braceDepth = 0;
        var tokenStart = -1;

        for (var i = 0; i < raw.Length; i++)
        {
            var ch = raw[i];
            if (ch == '(') parenDepth++;
            else if (ch == ')' && parenDepth > 0) parenDepth--;
            else if (ch == '{') braceDepth++;
            else if (ch == '}' && braceDepth > 0) braceDepth--;

            var isWs = ch is ' ' or '\t' or '\r' or '\n';
            if (isWs && parenDepth == 0 && braceDepth == 0)
            {
                if (tokenStart >= 0)
                {
                    result.Add(raw.Substring(tokenStart, i - tokenStart));
                    tokenStart = -1;
                }
            }
            else if (tokenStart < 0)
            {
                tokenStart = i;
            }
        }

        if (tokenStart >= 0)
        {
            result.Add(raw.Substring(tokenStart));
        }

        return result;
    }

    private static bool TryEvaluateFontWeight(
        string raw,
        in AliasToken token,
        IHotReloadTokenResolver? customTokenResolver,
        out int weight)
    {
        if (CssValueParser.TryParseFontWeight(raw, out weight))
        {
            return true;
        }

        if (TryEvaluateFloat(raw.Trim(), in token, customTokenResolver, out var numeric) && numeric > 0f)
        {
            weight = (int)MathF.Round(numeric);
            return true;
        }

        weight = 400;
        return false;
    }

    /// <summary>Validates and normalizes a CSS <c>font-family</c> value without reflection.</summary>
    public static bool TryEvaluateFontFamily(string raw, out string normalizedFamily)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            normalizedFamily = string.Empty;
            return false;
        }

        var trimmed = raw.Trim();
        if (trimmed.StartsWith('{') && trimmed.EndsWith('}'))
        {
            var expr = trimmed.Substring(1, trimmed.Length - 2).Trim();
            if (expr.Length >= 2 && expr[0] == '"' && expr[^1] == '"')
            {
                return CssPropertyCatalog.TryParseFontFamily(expr, out normalizedFamily);
            }

            normalizedFamily = string.Empty;
            return false;
        }

        return CssPropertyCatalog.TryParseFontFamily(trimmed, out normalizedFamily);
    }

    /// <summary>Evaluates a float literal (with optional px suffix) or {token.*} expression without reflection.</summary>
    public static bool TryEvaluateFloat(string raw, in AliasToken token, out float value)
        => TryEvaluateFloat(raw, in token, customTokenResolver: null, out value);

    /// <summary>Evaluates a float literal, {token.*} expression, or arithmetic token expression with optional custom token resolution.</summary>
    public static bool TryEvaluateFloat(
        string raw,
        in AliasToken token,
        IHotReloadTokenResolver? customTokenResolver,
        out float value)
    {
        var trimmed = raw.Trim();
        if (trimmed.StartsWith('{') && trimmed.EndsWith('}'))
        {
            var expr = trimmed.Substring(1, trimmed.Length - 2).Trim();
            return TryEvaluateFloatExpression(expr, in token, customTokenResolver, out value);
        }

        if (trimmed.EndsWith("px", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed.Substring(0, trimmed.Length - 2).Trim();
        }
        else if (trimmed.EndsWith("f", StringComparison.OrdinalIgnoreCase) && trimmed.Length > 1)
        {
            trimmed = trimmed.Substring(0, trimmed.Length - 1).Trim();
        }

        return float.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryEvaluateFloatExpression(
        string expr,
        in AliasToken token,
        IHotReloadTokenResolver? customTokenResolver,
        out float value)
    {
        expr = UnwrapOuterParens(expr.Trim());
        if (expr.Length == 0)
        {
            value = 0f;
            return false;
        }

        if (TryParseCSharpFloatLiteral(expr, out value))
        {
            return true;
        }

        if (TryResolveTokenFloat(expr, in token, out value))
        {
            return true;
        }

        if (customTokenResolver is not null && customTokenResolver.TryResolveFloat(expr, out value))
        {
            return true;
        }

        var splitIdx = FindLowestPrecedenceBinaryOp(expr, out var op);
        if (splitIdx > 0 && splitIdx < expr.Length - 1)
        {
            var leftStr = expr.Substring(0, splitIdx).Trim();
            var rightStr = expr.Substring(splitIdx + 1).Trim();
            if (TryEvaluateFloatExpression(leftStr, in token, customTokenResolver, out var l) &&
                TryEvaluateFloatExpression(rightStr, in token, customTokenResolver, out var r))
            {
                value = op switch
                {
                    '+' => l + r,
                    '-' => l - r,
                    '*' => l * r,
                    '/' => MathF.Abs(r) > 1e-6f ? l / r : 0f,
                    _ => 0f
                };
                return float.IsFinite(value);
            }
        }

        value = 0f;
        return false;
    }

    private static int FindLowestPrecedenceBinaryOp(string expr, out char op)
    {
        op = '\0';
        var depth = 0;
        var bestIdx = -1;
        var bestPrec = int.MaxValue;

        for (var i = expr.Length - 1; i >= 1; i--)
        {
            var ch = expr[i];
            if (ch == ')') depth++;
            else if (ch == '(' && depth > 0) depth--;
            if (depth != 0) continue;

            if (ch is '+' or '-')
            {
                var prev = expr[i - 1];
                if (prev is 'e' or 'E' or '(' or '+' or '-' or '*' or '/') continue;
                op = ch;
                return i;
            }
            if (ch is '*' or '/' && bestPrec > 2)
            {
                bestPrec = 2;
                bestIdx = i;
                op = ch;
            }
        }

        return bestIdx;
    }

    /// <summary>Evaluates a hex/rgb/rgba/hsl/hsla/named color literal, {token.*} expression, or LESS color expression without reflection.</summary>
    public static bool TryEvaluateColor(string raw, in AliasToken token, out ColorRgba color)
        => TryEvaluateColor(raw, in token, customTokenResolver: null, out color);

    /// <summary>Evaluates a color literal, {token.*} expression, or LESS color expression with optional custom token resolution.</summary>
    public static bool TryEvaluateColor(
        string raw,
        in AliasToken token,
        IHotReloadTokenResolver? customTokenResolver,
        out ColorRgba color)
    {
        var trimmed = raw.Trim();
        if (trimmed.StartsWith('{') && trimmed.EndsWith('}'))
        {
            var expr = trimmed.Substring(1, trimmed.Length - 2).Trim();
            return TryEvaluateColorExpression(expr, in token, customTokenResolver, out color);
        }

        if (string.Equals(trimmed, "transparent", StringComparison.OrdinalIgnoreCase))
        {
            color = new ColorRgba(0, 0, 0, 0);
            return true;
        }

        if (ColorRgba.TryParse(trimmed, out color))
        {
            return true;
        }

        if (trimmed.StartsWith('#'))
        {
            return TryParseHexColor(trimmed.AsSpan(), out color);
        }

        if (trimmed.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("rgba(", StringComparison.OrdinalIgnoreCase))
        {
            return TryParseRgbColor(trimmed, out color);
        }

        color = default;
        return false;
    }

    private static bool TryEvaluateColorExpression(
        string expr,
        in AliasToken token,
        IHotReloadTokenResolver? customTokenResolver,
        out ColorRgba color)
    {
        expr = UnwrapOuterParens(expr.Trim());
        if (TryResolveTokenColor(expr, in token, out color))
        {
            return true;
        }

        if (customTokenResolver is not null && customTokenResolver.TryResolveColor(expr, out color))
        {
            return true;
        }

        // new ColorRgba(r, g, b, a) emitted by LESS compiler
        if ((expr.StartsWith("new ColorRgba(", StringComparison.Ordinal) ||
             expr.StartsWith("new global::WowUI.Style.ColorRgba(", StringComparison.Ordinal)) &&
            expr.EndsWith(')'))
        {
            var openParen = expr.IndexOf('(');
            var args = SplitTopLevelArgs(expr.Substring(openParen + 1, expr.Length - openParen - 2));
            if (args.Count is 3 or 4 &&
                byte.TryParse(args[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var cr) &&
                byte.TryParse(args[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var cg) &&
                byte.TryParse(args[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var cb))
            {
                byte ca = 255;
                if (args.Count == 3 || byte.TryParse(args[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out ca))
                {
                    color = new ColorRgba(cr, cg, cb, ca);
                    return true;
                }
            }
        }

        // ColorRgba.FromHex("#RRGGBB")
        if ((expr.StartsWith("ColorRgba.FromHex(", StringComparison.Ordinal) ||
             expr.StartsWith("global::WowUI.Style.ColorRgba.FromHex(", StringComparison.Ordinal)) &&
            expr.EndsWith(')'))
        {
            var open = expr.IndexOf('(');
            var arg = expr.Substring(open + 1, expr.Length - open - 2).Trim().Trim('"');
            return TryParseHexColor(arg.AsSpan(), out color);
        }

        // ({colorCode}).WithAlpha({amtCode}) or expr.WithAlpha(amt)
        const string withAlphaMarker = ".WithAlpha(";
        var waIdx = expr.LastIndexOf(withAlphaMarker, StringComparison.Ordinal);
        if (waIdx > 0 && expr.EndsWith(')'))
        {
            var innerColorExpr = expr.Substring(0, waIdx);
            var alphaStr = expr.Substring(waIdx + withAlphaMarker.Length, expr.Length - (waIdx + withAlphaMarker.Length) - 1);
            if (TryEvaluateColorExpression(innerColorExpr, in token, customTokenResolver, out var baseCol) &&
                TryEvaluateFloatExpression(alphaStr, in token, customTokenResolver, out var alpha))
            {
                color = baseCol.WithAlpha(alpha);
                return true;
            }
        }

        // FastColor.Lighten(c, amt) / FastColor.Darken(c, amt)
        if (expr.StartsWith("FastColor.Lighten(", StringComparison.Ordinal) && expr.EndsWith(')'))
        {
            var args = SplitTopLevelArgs(expr.Substring("FastColor.Lighten(".Length, expr.Length - "FastColor.Lighten(".Length - 1));
            if (args.Count == 2 &&
                TryEvaluateColorExpression(args[0], in token, customTokenResolver, out var c) &&
                TryEvaluateFloatExpression(args[1], in token, customTokenResolver, out var amt))
            {
                color = FastColor.Lighten(c, amt);
                return true;
            }
        }

        if (expr.StartsWith("FastColor.Darken(", StringComparison.Ordinal) && expr.EndsWith(')'))
        {
            var args = SplitTopLevelArgs(expr.Substring("FastColor.Darken(".Length, expr.Length - "FastColor.Darken(".Length - 1));
            if (args.Count == 2 &&
                TryEvaluateColorExpression(args[0], in token, customTokenResolver, out var c) &&
                TryEvaluateFloatExpression(args[1], in token, customTokenResolver, out var amt))
            {
                color = FastColor.Darken(c, amt);
                return true;
            }
        }

        // FastColor.Mix(b, a, weight)
        if (expr.StartsWith("FastColor.Mix(", StringComparison.Ordinal) && expr.EndsWith(')'))
        {
            var args = SplitTopLevelArgs(expr.Substring("FastColor.Mix(".Length, expr.Length - "FastColor.Mix(".Length - 1));
            if (args.Count == 3
                && TryEvaluateColorExpression(args[0], in token, customTokenResolver, out var bCol)
                && TryEvaluateColorExpression(args[1], in token, customTokenResolver, out var aCol)
                && TryEvaluateFloatExpression(args[2], in token, customTokenResolver, out var w))
            {
                color = FastColor.Mix(bCol, aCol, w);
                return true;
            }
        }

        if (expr.StartsWith('#'))
        {
            return TryParseHexColor(expr.AsSpan(), out color);
        }

        color = default;
        return false;
    }

    private static string UnwrapOuterParens(string s)
    {
        while (s.Length >= 2 && s[0] == '(' && s[^1] == ')')
        {
            var depth = 0;
            var wrapsAll = true;
            for (var i = 0; i < s.Length; i++)
            {
                if (s[i] == '(') depth++;
                else if (s[i] == ')')
                {
                    depth--;
                    if (depth == 0 && i < s.Length - 1)
                    {
                        wrapsAll = false;
                        break;
                    }
                }
            }
            if (!wrapsAll || depth != 0) break;
            s = s.Substring(1, s.Length - 2).Trim();
        }
        return s;
    }

    private static List<string> SplitTopLevelArgs(string raw)
    {
        var result = new List<string>(3);
        var depth = 0;
        var start = 0;
        for (var i = 0; i < raw.Length; i++)
        {
            var ch = raw[i];
            if (ch == '(') depth++;
            else if (ch == ')' && depth > 0) depth--;
            else if (ch == ',' && depth == 0)
            {
                result.Add(raw.Substring(start, i - start).Trim());
                start = i + 1;
            }
        }
        if (start <= raw.Length) result.Add(raw.Substring(start).Trim());
        return result;
    }

    private static bool TryParseCSharpFloatLiteral(string raw, out float value)
    {
        var s = raw.Trim();
        if (s.EndsWith('f') || s.EndsWith('F')) s = s[..^1].Trim();
        return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryResolveTokenBoxShadow(string expr, in AliasToken token, out BoxShadowToken shadow)
    {
        if (expr.StartsWith("token.Alias.", StringComparison.Ordinal))
        {
            expr = string.Concat("token.", expr.AsSpan("token.Alias.".Length));
        }

        switch (expr)
        {
            case "token.BoxShadow":
                shadow = token.BoxShadow;
                return true;
            case "token.BoxShadowSecondary":
                shadow = token.BoxShadowSecondary;
                return true;
            case "token.BoxShadowTertiary":
                shadow = token.BoxShadowTertiary;
                return true;
            default:
                shadow = default;
                return false;
        }
    }

    private static bool TryResolveTokenFloat(string expr, in AliasToken token, out float value)
    {
        if (expr.StartsWith("token.Alias.", StringComparison.Ordinal))
        {
            expr = string.Concat("token.", expr.AsSpan("token.Alias.".Length));
        }
        else if (expr.StartsWith("token.Map.Seed.", StringComparison.Ordinal))
        {
            expr = string.Concat("token.", expr.AsSpan("token.Map.Seed.".Length));
        }
        else if (expr.StartsWith("token.Map.", StringComparison.Ordinal))
        {
            expr = string.Concat("token.", expr.AsSpan("token.Map.".Length));
        }

        switch (expr)
        {
            case "token.FontSize": value = token.FontSize; return true;
            case "token.FontSizeSM": value = token.FontSizeSM; return true;
            case "token.FontSizeLG": value = token.FontSizeLG; return true;
            case "token.FontSizeXL": value = token.FontSizeXL; return true;
            case "token.FontSizeIcon": value = token.FontSizeIcon; return true;
            case "token.FontSizeHeading1": value = token.FontSizeHeading1; return true;
            case "token.FontSizeHeading2": value = token.FontSizeHeading2; return true;
            case "token.FontSizeHeading3": value = token.FontSizeHeading3; return true;
            case "token.FontSizeHeading4": value = token.FontSizeHeading4; return true;
            case "token.FontSizeHeading5": value = token.FontSizeHeading5; return true;
            case "token.LineHeight": value = token.LineHeight; return true;
            case "token.LineHeightSM": value = token.LineHeightSM; return true;
            case "token.LineHeightLG": value = token.LineHeightLG; return true;
            case "token.LineHeightHeading1": value = token.LineHeightHeading1; return true;
            case "token.LineHeightHeading2": value = token.LineHeightHeading2; return true;
            case "token.LineHeightHeading3": value = token.LineHeightHeading3; return true;
            case "token.LineHeightHeading4": value = token.LineHeightHeading4; return true;
            case "token.LineHeightHeading5": value = token.LineHeightHeading5; return true;
            case "token.BorderRadius": value = token.BorderRadius; return true;
            case "token.BorderRadiusXS": value = token.BorderRadiusXS; return true;
            case "token.BorderRadiusSM": value = token.BorderRadiusSM; return true;
            case "token.BorderRadiusLG": value = token.BorderRadiusLG; return true;
            case "token.BorderRadiusOuter": value = token.BorderRadiusOuter; return true;
            case "token.LineWidth": value = token.LineWidth; return true;
            case "token.LineWidthBold": value = token.LineWidthBold; return true;
            case "token.LineWidthFocus": value = token.LineWidthFocus; return true;
            case "token.ControlOutlineWidth": value = token.ControlOutlineWidth; return true;
            case "token.ControlInteractiveSize": value = token.ControlInteractiveSize; return true;
            case "token.ControlHeightXS": value = token.ControlHeightXS; return true;
            case "token.ControlHeightSM": value = token.ControlHeightSM; return true;
            case "token.ControlHeight": value = token.ControlHeight; return true;
            case "token.ControlHeightLG": value = token.ControlHeightLG; return true;
            case "token.SizeXXS": value = token.SizeXXS; return true;
            case "token.SizeXS": value = token.SizeXS; return true;
            case "token.SizeSM": value = token.SizeSM; return true;
            case "token.Size": value = token.Size; return true;
            case "token.SizeMS": value = token.SizeMS; return true;
            case "token.SizeMD": value = token.SizeMD; return true;
            case "token.SizeLG": value = token.SizeLG; return true;
            case "token.SizeXL": value = token.SizeXL; return true;
            case "token.SizeXXL": value = token.SizeXXL; return true;
            case "token.SizeUnit": value = token.Map.Seed.SizeUnit; return true;
            case "token.SizeStep": value = token.Map.Seed.SizeStep; return true;
            case "token.PaddingXXS": value = token.PaddingXXS; return true;
            case "token.PaddingXS": value = token.PaddingXS; return true;
            case "token.PaddingSM": value = token.PaddingSM; return true;
            case "token.Padding": value = token.Padding; return true;
            case "token.PaddingMD": value = token.PaddingMD; return true;
            case "token.PaddingLG": value = token.PaddingLG; return true;
            case "token.PaddingXL": value = token.PaddingXL; return true;
            case "token.PaddingContentHorizontal": value = token.PaddingContentHorizontal; return true;
            case "token.PaddingContentHorizontalLG": value = token.PaddingContentHorizontalLG; return true;
            case "token.PaddingContentHorizontalSM": value = token.PaddingContentHorizontalSM; return true;
            case "token.PaddingContentVertical": value = token.PaddingContentVertical; return true;
            case "token.PaddingContentVerticalLG": value = token.PaddingContentVerticalLG; return true;
            case "token.PaddingContentVerticalSM": value = token.PaddingContentVerticalSM; return true;
            case "token.MarginXXS": value = token.MarginXXS; return true;
            case "token.MarginXS": value = token.MarginXS; return true;
            case "token.MarginSM": value = token.MarginSM; return true;
            case "token.Margin": value = token.Margin; return true;
            case "token.MarginMD": value = token.MarginMD; return true;
            case "token.MarginLG": value = token.MarginLG; return true;
            case "token.MarginXL": value = token.MarginXL; return true;
            case "token.MarginXXL": value = token.MarginXXL; return true;
            case "token.MotionDurationFastMs": value = token.MotionDurationFastMs; return true;
            case "token.MotionDurationMidMs": value = token.MotionDurationMidMs; return true;
            case "token.MotionDurationSlowMs": value = token.MotionDurationSlowMs; return true;
            case "token.FontWeightStrong": value = token.FontWeightStrong; return true;
            case "token.OpacityLoading": value = token.OpacityLoading; return true;
            case "token.OpacityImage": value = token.OpacityImage; return true;
            case "token.ZIndexBase": value = token.ZIndexBase; return true;
            case "token.ZIndexPopupBase": value = token.ZIndexPopupBase; return true;
            default:
                value = 0f;
                return false;
        }
    }

    private static bool TryResolveTokenColor(string expr, in AliasToken token, out ColorRgba color)
    {
        if (expr.StartsWith("token.Alias.", StringComparison.Ordinal))
        {
            expr = string.Concat("token.", expr.AsSpan("token.Alias.".Length));
        }
        else if (expr.StartsWith("token.Map.Seed.", StringComparison.Ordinal))
        {
            expr = string.Concat("token.", expr.AsSpan("token.Map.Seed.".Length));
        }
        else if (expr.StartsWith("token.Map.", StringComparison.Ordinal))
        {
            expr = string.Concat("token.", expr.AsSpan("token.Map.".Length));
        }

        switch (expr)
        {
            case "token.ColorPrimary": color = token.ColorPrimary; return true;
            case "token.ColorPrimaryBg": color = token.ColorPrimaryBg; return true;
            case "token.ColorPrimaryBgHover": color = token.ColorPrimaryBgHover; return true;
            case "token.ColorPrimaryBorder": color = token.ColorPrimaryBorder; return true;
            case "token.ColorPrimaryBorderHover": color = token.ColorPrimaryBorderHover; return true;
            case "token.ColorPrimaryHover": color = token.ColorPrimaryHover; return true;
            case "token.ColorPrimaryActive": color = token.ColorPrimaryActive; return true;
            case "token.ColorPrimaryTextHover": color = token.ColorPrimaryTextHover; return true;
            case "token.ColorPrimaryText": color = token.ColorPrimaryText; return true;
            case "token.ColorPrimaryTextActive": color = token.ColorPrimaryTextActive; return true;

            case "token.ColorSuccess": color = token.ColorSuccess; return true;
            case "token.ColorSuccessBg": color = token.ColorSuccessBg; return true;
            case "token.ColorSuccessBgHover": color = token.ColorSuccessBgHover; return true;
            case "token.ColorSuccessBorder": color = token.ColorSuccessBorder; return true;
            case "token.ColorSuccessBorderHover": color = token.ColorSuccessBorderHover; return true;
            case "token.ColorSuccessHover": color = token.ColorSuccessHover; return true;
            case "token.ColorSuccessActive": color = token.ColorSuccessActive; return true;
            case "token.ColorSuccessTextHover": color = token.ColorSuccessTextHover; return true;
            case "token.ColorSuccessText": color = token.ColorSuccessText; return true;
            case "token.ColorSuccessTextActive": color = token.ColorSuccessTextActive; return true;

            case "token.ColorWarning": color = token.ColorWarning; return true;
            case "token.ColorWarningBg": color = token.ColorWarningBg; return true;
            case "token.ColorWarningBgHover": color = token.ColorWarningBgHover; return true;
            case "token.ColorWarningBorder": color = token.ColorWarningBorder; return true;
            case "token.ColorWarningBorderHover": color = token.ColorWarningBorderHover; return true;
            case "token.ColorWarningHover": color = token.ColorWarningHover; return true;
            case "token.ColorWarningActive": color = token.ColorWarningActive; return true;
            case "token.ColorWarningTextHover": color = token.ColorWarningTextHover; return true;
            case "token.ColorWarningText": color = token.ColorWarningText; return true;
            case "token.ColorWarningTextActive": color = token.ColorWarningTextActive; return true;

            case "token.ColorError": color = token.ColorError; return true;
            case "token.ColorErrorBg": color = token.ColorErrorBg; return true;
            case "token.ColorErrorBgHover": color = token.ColorErrorBgHover; return true;
            case "token.ColorErrorBorder": color = token.ColorErrorBorder; return true;
            case "token.ColorErrorBorderHover": color = token.ColorErrorBorderHover; return true;
            case "token.ColorErrorHover": color = token.ColorErrorHover; return true;
            case "token.ColorErrorActive": color = token.ColorErrorActive; return true;
            case "token.ColorErrorTextHover": color = token.ColorErrorTextHover; return true;
            case "token.ColorErrorText": color = token.ColorErrorText; return true;
            case "token.ColorErrorTextActive": color = token.ColorErrorTextActive; return true;

            case "token.ColorInfo": color = token.ColorInfo; return true;
            case "token.ColorInfoBg": color = token.ColorInfoBg; return true;
            case "token.ColorInfoBgHover": color = token.ColorInfoBgHover; return true;
            case "token.ColorInfoBorder": color = token.ColorInfoBorder; return true;
            case "token.ColorInfoBorderHover": color = token.ColorInfoBorderHover; return true;
            case "token.ColorInfoHover": color = token.ColorInfoHover; return true;
            case "token.ColorInfoActive": color = token.ColorInfoActive; return true;
            case "token.ColorInfoTextHover": color = token.ColorInfoTextHover; return true;
            case "token.ColorInfoText": color = token.ColorInfoText; return true;
            case "token.ColorInfoTextActive": color = token.ColorInfoTextActive; return true;

            case "token.ColorWhite": color = token.ColorWhite; return true;
            case "token.ColorBgBase": color = token.ColorBgBase; return true;
            case "token.ColorBgContainer": color = token.ColorBgContainer; return true;
            case "token.ColorBgElevated": color = token.ColorBgElevated; return true;
            case "token.ColorBgLayout": color = token.ColorBgLayout; return true;
            case "token.ColorBgSpotlight": color = token.ColorBgSpotlight; return true;
            case "token.ColorBgMask": color = token.ColorBgMask; return true;
            case "token.ColorBgContainerDisabled": color = token.ColorBgContainerDisabled; return true;
            case "token.ColorBgTextHover": color = token.ColorBgTextHover; return true;
            case "token.ColorBgTextActive": color = token.ColorBgTextActive; return true;
            case "token.ColorTextBase": color = token.Map.Seed.ColorTextBase; return true;
            case "token.ColorText": color = token.ColorText; return true;
            case "token.ColorTextSecondary": color = token.ColorTextSecondary; return true;
            case "token.ColorTextTertiary": color = token.ColorTextTertiary; return true;
            case "token.ColorTextQuaternary": color = token.ColorTextQuaternary; return true;
            case "token.ColorTextDisabled": color = token.ColorTextDisabled; return true;
            case "token.ColorTextPlaceholder": color = token.ColorTextPlaceholder; return true;
            case "token.ColorTextHeading": color = token.ColorTextHeading; return true;
            case "token.ColorTextLabel": color = token.ColorTextLabel; return true;
            case "token.ColorTextDescription": color = token.ColorTextDescription; return true;
            case "token.ColorTextLightSolid": color = token.ColorTextLightSolid; return true;
            case "token.ColorIcon": color = token.ColorIcon; return true;
            case "token.ColorIconHover": color = token.ColorIconHover; return true;
            case "token.ColorFill": color = token.ColorFill; return true;
            case "token.ColorFillSecondary": color = token.ColorFillSecondary; return true;
            case "token.ColorFillTertiary": color = token.ColorFillTertiary; return true;
            case "token.ColorFillQuaternary": color = token.ColorFillQuaternary; return true;
            case "token.ColorFillAlter": color = token.ColorFillAlter; return true;
            case "token.ColorFillContent": color = token.ColorFillContent; return true;
            case "token.ColorFillContentHover": color = token.ColorFillContentHover; return true;
            case "token.ColorBorder": color = token.ColorBorder; return true;
            case "token.ColorBorderSecondary": color = token.ColorBorderSecondary; return true;
            case "token.ColorBorderBg": color = token.ColorBorderBg; return true;
            case "token.ColorSplit": color = token.ColorSplit; return true;
            case "token.ColorLink": color = token.ColorLink; return true;
            case "token.ColorLinkHover": color = token.ColorLinkHover; return true;
            case "token.ColorLinkActive": color = token.ColorLinkActive; return true;
            case "token.ControlOutline": color = token.ControlOutline; return true;
            case "token.ColorErrorOutline": color = token.ColorErrorOutline; return true;
            case "token.ColorWarningOutline": color = token.ColorWarningOutline; return true;
            case "token.ControlItemBgHover": color = token.ControlItemBgHover; return true;
            case "token.ControlItemBgActive": color = token.ControlItemBgActive; return true;
            case "token.ControlItemBgActiveHover": color = token.ControlItemBgActiveHover; return true;
            case "token.ControlItemBgActiveDisabled": color = token.ControlItemBgActiveDisabled; return true;
            case "token.ControlTmpOutline": color = token.ControlTmpOutline; return true;
            default:
                color = default;
                return false;
        }
    }

    private static bool TryParseHexColor(ReadOnlySpan<char> hex, out ColorRgba color)
    {
        color = default;
        if (hex.StartsWith("#")) hex = hex[1..];

        if (hex.Length == 3)
        {
            if (TryParseHexNibble(hex[0], out var r) &&
                TryParseHexNibble(hex[1], out var g) &&
                TryParseHexNibble(hex[2], out var b))
            {
                color = new ColorRgba((byte)((r << 4) | r), (byte)((g << 4) | g), (byte)((b << 4) | b), 255);
                return true;
            }
            return false;
        }

        if (hex.Length == 6)
        {
            if (byte.TryParse(hex[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r) &&
                byte.TryParse(hex[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g) &&
                byte.TryParse(hex[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
            {
                color = new ColorRgba(r, g, b, 255);
                return true;
            }
            return false;
        }

        if (hex.Length == 8)
        {
            if (byte.TryParse(hex[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r) &&
                byte.TryParse(hex[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g) &&
                byte.TryParse(hex[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b) &&
                byte.TryParse(hex[6..8], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var a))
            {
                color = new ColorRgba(r, g, b, a);
                return true;
            }
            return false;
        }

        return false;
    }

    private static bool TryParseHexNibble(char ch, out byte nibble)
    {
        if (ch >= '0' && ch <= '9') { nibble = (byte)(ch - '0'); return true; }
        if (ch >= 'a' && ch <= 'f') { nibble = (byte)(ch - 'a' + 10); return true; }
        if (ch >= 'A' && ch <= 'F') { nibble = (byte)(ch - 'A' + 10); return true; }
        nibble = 0;
        return false;
    }

    private static bool TryParseRgbColor(string raw, out ColorRgba color)
    {
        color = default;
        var open = raw.IndexOf('(');
        var close = raw.LastIndexOf(')');
        if (open < 0 || close <= open) return false;

        var inner = raw.Substring(open + 1, close - open - 1);
        var parts = inner.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 3 or > 4) return false;

        if (!byte.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var r) ||
            !byte.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var g) ||
            !byte.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var b))
        {
            return false;
        }

        byte a = 255;
        if (parts.Length == 4)
        {
            if (!float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var af))
            {
                return false;
            }
            a = af <= 1f ? (byte)Math.Clamp(MathF.Round(af * 255f), 0f, 255f) : (byte)Math.Clamp(MathF.Round(af), 0f, 255f);
        }

        color = new ColorRgba(r, g, b, a);
        return true;
    }

    private static double ElapsedMs(long start, long end)
        => (end - start) * 1000.0 / Stopwatch.Frequency;
}
