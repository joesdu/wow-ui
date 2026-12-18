using System.Globalization;
using WowUI.Compiler.Core;

namespace WowUI.LanguageServer;

/// <summary>
/// Virtual C# projection of a <c>.wowui</c> component with a deterministic bidirectional UTF-16 source map
/// linking component declarations, <c>@param</c> / <c>@component</c> parameters, <c>&lt;script&gt;</c> / body code,
/// template <c>{expr}</c> / control-flow expressions, and inline or external <c>.css</c>/<c>.less</c> <c>{token.*}</c>
/// expressions to the emitted <c>.g.cs</c> document.
/// </summary>
public sealed class WowUiProjectedDocument
{
    private readonly IncrementalTextBuffer _sourceBuffer;
    private readonly IncrementalTextBuffer _projectedBuffer;
    private readonly Dictionary<string, IncrementalTextBuffer>? _externalBuffers;

    /// <summary>Original <c>.wowui</c> document URI.</summary>
    public string SourceUri { get; }

    /// <summary>Deterministic virtual C# projection URI (<c>&lt;sourceUri&gt;.g.cs</c>).</summary>
    public string ProjectedUri { get; }

    /// <summary>Document version matching the source buffer.</summary>
    public int Version { get; }

    /// <summary>Projected deterministic C# source code emitted via <see cref="WowUiCodeEmitter"/>.</summary>
    public string Code => _projectedBuffer.Text;

    /// <summary>True when the template body was incomplete/broken and a design-time fallback skeleton was emitted.</summary>
    public bool IsFallback { get; }

    /// <summary>True when the component declaration header or parameter list contained syntax errors.</summary>
    public bool HeaderIncomplete { get; }

    /// <summary>Fully qualified C# component name (e.g. <c>Market.Pages.Owner.EditorCard</c>).</summary>
    public string? ComponentFullName { get; }

    /// <summary>Ordered bidirectional UTF-16 source mappings between source files and projected <c>.g.cs</c>.</summary>
    public IReadOnlyList<ProjectedSourceMapping> Mappings { get; }

    internal WowUiProjectedDocument(
        string sourceUri,
        string projectedUri,
        int version,
        IncrementalTextBuffer sourceBuffer,
        IncrementalTextBuffer projectedBuffer,
        IReadOnlyList<ProjectedSourceMapping> mappings,
        bool isFallback = false,
        bool headerIncomplete = false,
        string? componentFullName = null,
        Dictionary<string, IncrementalTextBuffer>? externalBuffers = null)
    {
        SourceUri = sourceUri;
        ProjectedUri = projectedUri;
        Version = version;
        _sourceBuffer = sourceBuffer;
        _projectedBuffer = projectedBuffer;
        Mappings = mappings;
        IsFallback = isFallback;
        HeaderIncomplete = headerIncomplete;
        ComponentFullName = componentFullName;
        _externalBuffers = externalBuffers;
    }

    /// <summary>Maps a 0-based UTF-16 offset in the <c>.wowui</c> source to its corresponding offset and position in the projected C# file.</summary>
    public bool TryMapSourceToProjected(int sourceOffset, out int projectedOffset, out LspPosition projectedPosition)
    {
        for (var i = 0; i < Mappings.Count; i++)
        {
            var m = Mappings[i];
            if (m.SourceUri is not null && !SameUri(m.SourceUri, SourceUri))
            {
                continue;
            }
            var srcEnd = m.SourceStartOffset + m.SourceLength;
            if (sourceOffset >= m.SourceStartOffset && sourceOffset <= srcEnd)
            {
                var delta = sourceOffset - m.SourceStartOffset;
                var clampedDelta = Math.Min(delta, m.ProjectedLength);
                projectedOffset = m.ProjectedStartOffset + clampedDelta;
                projectedPosition = _projectedBuffer.GetPosition(projectedOffset);
                return true;
            }
        }

        projectedOffset = -1;
        projectedPosition = new LspPosition(0, 0);
        return false;
    }

    /// <summary>Maps a 0-based LSP position in the <c>.wowui</c> source to its projected C# position.</summary>
    public bool TryMapSourceToProjected(LspPosition sourcePosition, out LspPosition projectedPosition)
    {
        ArgumentNullException.ThrowIfNull(sourcePosition);
        var offset = _sourceBuffer.GetOffset(sourcePosition);
        return TryMapSourceToProjected(offset, out _, out projectedPosition);
    }

    /// <summary>Maps a 0-based LSP position in either the <c>.wowui</c> file or an imported external stylesheet to its projected C# position and mapping kind.</summary>
    public bool TryMapSourceToProjected(string uri, LspPosition sourcePosition, out LspPosition projectedPosition, out string kind)
    {
        ArgumentNullException.ThrowIfNull(sourcePosition);

        var isPrimary = SameUri(uri, SourceUri);
        IncrementalTextBuffer? targetBuffer = isPrimary ? _sourceBuffer : FindExternalBuffer(uri);
        if (targetBuffer is not null)
        {
            var sourceOffset = targetBuffer.GetOffset(sourcePosition);
            for (var i = 0; i < Mappings.Count; i++)
            {
                var m = Mappings[i];
                var mappingIsPrimary = m.SourceUri is null || SameUri(m.SourceUri, SourceUri);
                if (isPrimary != mappingIsPrimary) continue;
                if (!isPrimary && !SameUri(m.SourceUri!, uri)) continue;

                var srcEnd = m.SourceStartOffset + m.SourceLength;
                if (sourceOffset >= m.SourceStartOffset && sourceOffset <= srcEnd)
                {
                    var delta = sourceOffset - m.SourceStartOffset;
                    var clampedDelta = Math.Min(delta, m.ProjectedLength);
                    projectedPosition = _projectedBuffer.GetPosition(m.ProjectedStartOffset + clampedDelta);
                    kind = m.Kind;
                    return true;
                }
            }
        }
        else
        {
            // Fallback range match when external buffer was not cached
            for (var i = 0; i < Mappings.Count; i++)
            {
                var m = Mappings[i];
                var mUri = m.SourceUri ?? SourceUri;
                if (!SameUri(mUri, uri)) continue;
                if (ComparePos(sourcePosition, m.SourceRange.Start) >= 0 && ComparePos(sourcePosition, m.SourceRange.End) <= 0)
                {
                    projectedPosition = m.ProjectedRange.Start;
                    kind = m.Kind;
                    return true;
                }
            }
        }

        projectedPosition = new LspPosition(0, 0);
        kind = string.Empty;
        return false;
    }

    /// <summary>Maps a 0-based UTF-16 offset in the projected C# document back to the <c>.wowui</c> source.</summary>
    public bool TryMapProjectedToSource(int projectedOffset, out int sourceOffset, out LspPosition sourcePosition)
    {
        for (var i = 0; i < Mappings.Count; i++)
        {
            var m = Mappings[i];
            var projEnd = m.ProjectedStartOffset + m.ProjectedLength;
            if (projectedOffset >= m.ProjectedStartOffset && projectedOffset <= projEnd)
            {
                var delta = projectedOffset - m.ProjectedStartOffset;
                var clampedDelta = Math.Min(delta, m.SourceLength);
                sourceOffset = m.SourceStartOffset + clampedDelta;
                var targetBuf = (m.SourceUri is not null && !SameUri(m.SourceUri, SourceUri))
                    ? FindExternalBuffer(m.SourceUri) ?? _sourceBuffer
                    : _sourceBuffer;
                sourcePosition = targetBuf.GetPosition(sourceOffset);
                return true;
            }
        }

        sourceOffset = -1;
        sourcePosition = new LspPosition(0, 0);
        return false;
    }

    /// <summary>Maps a 0-based LSP position in the projected C# document back to the <c>.wowui</c> source.</summary>
    public bool TryMapProjectedToSource(LspPosition projectedPosition, out LspPosition sourcePosition)
    {
        ArgumentNullException.ThrowIfNull(projectedPosition);
        var offset = _projectedBuffer.GetOffset(projectedPosition);
        return TryMapProjectedToSource(offset, out _, out sourcePosition);
    }

    /// <summary>Maps a 0-based LSP position in the projected C# document back to its exact originating URI (<c>.wowui</c> or external <c>.css</c>/<c>.less</c>), position, and kind.</summary>
    public bool TryMapProjectedToSource(LspPosition projectedPosition, out string targetUri, out LspPosition sourcePosition, out string kind)
    {
        ArgumentNullException.ThrowIfNull(projectedPosition);
        var projectedOffset = _projectedBuffer.GetOffset(projectedPosition);

        for (var i = 0; i < Mappings.Count; i++)
        {
            var m = Mappings[i];
            var projEnd = m.ProjectedStartOffset + m.ProjectedLength;
            if (projectedOffset >= m.ProjectedStartOffset && projectedOffset <= projEnd)
            {
                var delta = projectedOffset - m.ProjectedStartOffset;
                var clampedDelta = Math.Min(delta, m.SourceLength);
                targetUri = m.SourceUri ?? SourceUri;
                kind = m.Kind;

                if (m.SourceUri is null || SameUri(m.SourceUri, SourceUri))
                {
                    sourcePosition = _sourceBuffer.GetPosition(m.SourceStartOffset + clampedDelta);
                }
                else
                {
                    var extBuf = FindExternalBuffer(m.SourceUri);
                    sourcePosition = extBuf is not null
                        ? extBuf.GetPosition(m.SourceStartOffset + clampedDelta)
                        : new LspPosition(m.SourceRange.Start.Line, m.SourceRange.Start.Character + clampedDelta);
                }
                return true;
            }
        }

        targetUri = SourceUri;
        sourcePosition = new LspPosition(0, 0);
        kind = string.Empty;
        return false;
    }

    /// <summary>Converts this projection into the wire DTO returned by <c>wowui/projectedDocument</c> and <c>wowui/projectedDocumentChanged</c>.</summary>
    public ProjectedDocumentResult ToResult()
        => new(SourceUri, ProjectedUri, Version, Code, Mappings, IsFallback, HeaderIncomplete, ComponentFullName);

    private IncrementalTextBuffer? FindExternalBuffer(string uri)
    {
        if (_externalBuffers is null) return null;
        var key = WorkspaceSymbolIndex.NormalizeKey(uri);
        return _externalBuffers.TryGetValue(key, out var buf) ? buf : null;
    }

    private static bool SameUri(string a, string b)
        => string.Equals(WorkspaceSymbolIndex.NormalizeKey(a), WorkspaceSymbolIndex.NormalizeKey(b), StringComparison.OrdinalIgnoreCase);

    private static int ComparePos(LspPosition a, LspPosition b)
        => a.Line != b.Line ? a.Line.CompareTo(b.Line) : a.Character.CompareTo(b.Character);
}

/// <summary>
/// Builds deterministic, fault-tolerant <see cref="WowUiProjectedDocument"/> instances for Roslyn C# projection hosts
/// (VS Code C# Dev Kit / Visual Studio Roslyn) using <see cref="WowUiCodeEmitter"/> with zero reflection.
/// </summary>
public static class WowUiCSharpProjection
{
    /// <summary>Projects a parsed <c>.wowui</c> document into C# and computes its bidirectional UTF-16 source map.</summary>
    public static WowUiProjectedDocument Project(string sourceUri, IncrementalTextBuffer sourceBuffer, WowUiDocument doc)
        => Project(sourceUri, sourceBuffer, doc, emitOptions: null, externalBufferLookup: null);

    /// <summary>
    /// Projects a parsed <c>.wowui</c> document into C# using optional cross-file <see cref="WowUiEmitOptions"/>
    /// and external stylesheet buffer lookup, automatically falling back to <see cref="WowUiCodeEmitter.EmitFallbackSkeleton"/>
    /// when the view template is missing or syntactically incomplete while preserving recoverable component signatures.
    /// </summary>
    public static WowUiProjectedDocument Project(
        string sourceUri,
        IncrementalTextBuffer sourceBuffer,
        WowUiDocument doc,
        WowUiEmitOptions? emitOptions,
        Func<string, IncrementalTextBuffer?>? externalBufferLookup = null)
    {
        ArgumentNullException.ThrowIfNull(sourceBuffer);
        ArgumentNullException.ThrowIfNull(doc);

        var isFallback = ShouldUseFallbackSkeleton(doc);
        var code = isFallback
            ? WowUiCodeEmitter.EmitFallbackSkeleton(doc, emitOptions)
            : WowUiCodeEmitter.EmitComponentCode(doc, emitOptions);

        var projectedBuffer = new IncrementalTextBuffer(code, sourceBuffer.Version);
        var externalBuffers = BuildExternalStyleBuffers(doc, externalBufferLookup);
        var mappings = ExtractMappings(sourceUri, sourceBuffer, projectedBuffer, doc, externalBuffers, externalBufferLookup);
        AppendExplicitDeclarationMappings(sourceBuffer, projectedBuffer, doc, mappings);

        var projectedUri = sourceUri.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
            ? sourceUri
            : sourceUri + ".g.cs";
        var fullName = string.IsNullOrWhiteSpace(doc.ComponentName)
            ? null
            : (string.IsNullOrWhiteSpace(doc.Namespace) ? doc.ComponentName : $"{doc.Namespace}.{doc.ComponentName}");

        return new WowUiProjectedDocument(
            sourceUri,
            projectedUri,
            sourceBuffer.Version,
            sourceBuffer,
            projectedBuffer,
            mappings,
            isFallback,
            doc.HasHeaderErrors,
            fullName,
            externalBuffers.Count > 0 ? externalBuffers : null);
    }

    private static bool ShouldUseFallbackSkeleton(WowUiDocument doc)
    {
        if (doc.TemplateRoot is null)
        {
            return true;
        }

        var docNormPath = WorkspaceSymbolIndex.NormalizeKey(doc.FilePath);
        for (var i = 0; i < doc.Diagnostics.Count; i++)
        {
            var d = doc.Diagnostics[i];
            if (d.Severity != WowDiagnosticSeverity.Error) continue;
            if (!string.IsNullOrEmpty(d.FilePath) &&
                !string.Equals(WorkspaceSymbolIndex.NormalizeKey(d.FilePath!), docNormPath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (d.Code is not ("WOW004" or "WOW005" or "WOW007" or "WOW028"))
            {
                continue;
            }

            // Treat fatal template / return-region errors as broken view -> emit fault-tolerant skeleton
            var inTemplate = !doc.TemplateSpan.IsEmpty &&
                             d.StartOffset >= doc.TemplateSpan.StartOffset &&
                             d.StartOffset <= doc.TemplateSpan.EndOffset;
            var inReturn = !doc.ReturnSpan.IsEmpty &&
                           d.StartOffset >= doc.ReturnSpan.StartOffset &&
                           d.StartOffset <= doc.ReturnSpan.EndOffset;
            if (inTemplate || inReturn || doc.TemplateSpan.IsEmpty)
            {
                return true;
            }
        }

        return false;
    }

    private static Dictionary<string, IncrementalTextBuffer> BuildExternalStyleBuffers(
        WowUiDocument doc,
        Func<string, IncrementalTextBuffer?>? externalBufferLookup)
    {
        var map = new Dictionary<string, IncrementalTextBuffer>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < doc.StyleSources.Count; i++)
        {
            var ss = doc.StyleSources[i];
            if (ss.Kind != WowStyleSourceKind.External || string.IsNullOrWhiteSpace(ss.FilePath))
            {
                continue;
            }

            var key = WorkspaceSymbolIndex.NormalizeKey(ss.FilePath);
            if (map.ContainsKey(key)) continue;

            var fromLookup = externalBufferLookup?.Invoke(ss.FilePath);
            map[key] = fromLookup ?? new IncrementalTextBuffer(ss.RawText);
        }
        return map;
    }

    private static List<ProjectedSourceMapping> ExtractMappings(
        string sourceUri,
        IncrementalTextBuffer sourceBuffer,
        IncrementalTextBuffer projectedBuffer,
        WowUiDocument doc,
        Dictionary<string, IncrementalTextBuffer> externalBuffers,
        Func<string, IncrementalTextBuffer?>? externalBufferLookup)
    {
        var mappings = new List<ProjectedSourceMapping>(16);
        var lineCount = projectedBuffer.LineCount;
        var primaryKey = WorkspaceSymbolIndex.NormalizeKey(string.IsNullOrEmpty(doc.FilePath) ? sourceUri : doc.FilePath);

        for (var lineIdx = 0; lineIdx < lineCount; lineIdx++)
        {
            var trimmed = projectedBuffer.GetLineText(lineIdx).TrimStart();
            if (!trimmed.StartsWith("#line ", StringComparison.Ordinal))
            {
                continue;
            }

            if (trimmed.StartsWith("#line default", StringComparison.Ordinal))
            {
                continue;
            }

            // Enhanced #line (L1, C1) - (L2, C2) offset "file"
            if (TryParseEnhancedLineDirective(trimmed, out var sLine, out var sCol, out var eLine, out var eCol, out var charOffset, out var directiveFilePath))
            {
                var defaultIdx = FindNextLineDefault(projectedBuffer, lineIdx + 1);
                if (defaultIdx <= lineIdx + 1)
                {
                    continue;
                }

                var isExternal = IsExternalDirectivePath(directiveFilePath, primaryKey);
                string? mappingSourceUri = null;
                var activeSrcBuffer = sourceBuffer;
                if (isExternal && !string.IsNullOrWhiteSpace(directiveFilePath))
                {
                    var extKey = WorkspaceSymbolIndex.NormalizeKey(directiveFilePath!);
                    mappingSourceUri = WorkspaceSymbolIndex.ToUri(directiveFilePath!);
                    if (!externalBuffers.TryGetValue(extKey, out var extBuf))
                    {
                        extBuf = externalBufferLookup?.Invoke(directiveFilePath!);
                        if (extBuf is not null) externalBuffers[extKey] = extBuf;
                    }
                    if (extBuf is null)
                    {
                        lineIdx = defaultIdx;
                        continue;
                    }
                    activeSrcBuffer = extBuf;
                }

                var projStartLine = lineIdx + 1;
                var projEndLine = defaultIdx - 1;

                if (sLine == eLine && projStartLine == projEndLine)
                {
                    var srcStart = activeSrcBuffer.GetOffset(new LspPosition(sLine - 1, sCol - 1));
                    var srcEnd = activeSrcBuffer.GetOffset(new LspPosition(eLine - 1, eCol - 1));
                    var srcLen = Math.Max(0, srcEnd - srcStart);
                    var srcText = srcLen > 0 ? activeSrcBuffer.Text.Substring(srcStart, srcLen) : string.Empty;

                    var projLineText = projectedBuffer.GetLineText(projStartLine);
                    var baseCol = Math.Min(Math.Max(0, charOffset), projLineText.Length);
                    var projStart = projectedBuffer.GetLineStartOffset(projStartLine) + baseCol;
                    var projRemainder = projLineText.Substring(baseCol);
                    var projLen = projRemainder.Length;

                    if (srcText.Length > 0)
                    {
                        var exactIdx = projRemainder.IndexOf(srcText, StringComparison.Ordinal);
                        if (exactIdx >= 0)
                        {
                            projStart += exactIdx;
                            projLen = srcText.Length;
                        }
                    }

                    if (srcLen > 0 && projLen > 0)
                    {
                        var kind = isExternal ? "style-token" : ClassifyKind(doc, srcStart);
                        mappings.Add(new ProjectedSourceMapping(
                            srcStart,
                            srcLen,
                            activeSrcBuffer.GetRange(srcStart, srcLen),
                            projStart,
                            projLen,
                            projectedBuffer.GetRange(projStart, projLen),
                            kind,
                            mappingSourceUri));
                    }
                }
                else
                {
                    var mappedLines = projEndLine - projStartLine + 1;
                    for (var k = 0; k < mappedLines; k++)
                    {
                        var srcLine0 = (sLine - 1) + k;
                        if (srcLine0 < 0 || srcLine0 >= activeSrcBuffer.LineCount) break;

                        var srcColStart = k == 0 ? Math.Max(0, sCol - 1) : 0;
                        var srcLineLen = activeSrcBuffer.GetLineLength(srcLine0);
                        var srcColEnd = (k == mappedLines - 1 && srcLine0 == eLine - 1)
                            ? Math.Min(Math.Max(srcColStart, eCol - 1), srcLineLen)
                            : srcLineLen;
                        var srcStart = activeSrcBuffer.GetLineStartOffset(srcLine0) + Math.Min(srcColStart, srcLineLen);
                        var srcLen = Math.Max(0, srcColEnd - srcColStart);

                        var pLine0 = projStartLine + k;
                        var pLineLen = projectedBuffer.GetLineLength(pLine0);
                        var pColStart = k == 0 ? Math.Min(Math.Max(0, charOffset), pLineLen) : 0;
                        var pStart = projectedBuffer.GetLineStartOffset(pLine0) + pColStart;
                        var pLen = Math.Max(0, pLineLen - pColStart);

                        if (srcLen > 0 && pLen > 0)
                        {
                            var kind = isExternal ? "style-token" : ClassifyKind(doc, srcStart);
                            mappings.Add(new ProjectedSourceMapping(
                                srcStart,
                                srcLen,
                                activeSrcBuffer.GetRange(srcStart, srcLen),
                                pStart,
                                pLen,
                                projectedBuffer.GetRange(pStart, pLen),
                                kind,
                                mappingSourceUri));
                        }
                    }
                }

                lineIdx = defaultIdx;
                continue;
            }

            // Standard #line <lineNumber> "file" (emitted for <script> / @component C# member block)
            if (TryParseSimpleLineDirective(trimmed, out var scriptLine1, out _))
            {
                var defaultIdx = FindNextLineDefault(projectedBuffer, lineIdx + 1);
                if (defaultIdx <= lineIdx + 1)
                {
                    continue;
                }

                var firstSrcCol = (!doc.ScriptSpan.IsEmpty && doc.ScriptSpan.StartLine == scriptLine1)
                    ? Math.Max(0, doc.ScriptSpan.StartColumn - 1)
                    : 0;
                var scriptEndOffset = !doc.ScriptSpan.IsEmpty ? doc.ScriptSpan.EndOffset : sourceBuffer.Length;

                var bodyLineCount = defaultIdx - (lineIdx + 1);
                for (var k = 0; k < bodyLineCount; k++)
                {
                    var pLine0 = lineIdx + 1 + k;
                    var srcLine0 = (scriptLine1 - 1) + k;
                    if (srcLine0 < 0 || srcLine0 >= sourceBuffer.LineCount) break;

                    var pLen = projectedBuffer.GetLineLength(pLine0);
                    if (pLen == 0) continue;

                    var srcColStart = k == 0 ? firstSrcCol : 0;
                    var srcLineStart = sourceBuffer.GetLineStartOffset(srcLine0);
                    var srcLineEnd = srcLineStart + sourceBuffer.GetLineLength(srcLine0);
                    if (srcLineEnd > scriptEndOffset)
                    {
                        srcLineEnd = scriptEndOffset;
                    }

                    var srcStart = Math.Min(srcLineStart + srcColStart, srcLineEnd);
                    var srcLen = Math.Max(0, srcLineEnd - srcStart);
                    if (srcLen == 0) continue;

                    var pStart = projectedBuffer.GetLineStartOffset(pLine0);
                    var mappedLen = Math.Min(srcLen, pLen);

                    mappings.Add(new ProjectedSourceMapping(
                        srcStart,
                        mappedLen,
                        sourceBuffer.GetRange(srcStart, mappedLen),
                        pStart,
                        mappedLen,
                        projectedBuffer.GetRange(pStart, mappedLen),
                        "script"));
                }

                lineIdx = defaultIdx;
            }
        }

        return mappings;
    }

    private static void AppendExplicitDeclarationMappings(
        IncrementalTextBuffer sourceBuffer,
        IncrementalTextBuffer projectedBuffer,
        WowUiDocument doc,
        List<ProjectedSourceMapping> mappings)
    {
        var hasCompDecl = false;
        var mappedParamOffsets = new HashSet<int>();
        for (var i = 0; i < mappings.Count; i++)
        {
            if (mappings[i].Kind == "component-declaration")
            {
                hasCompDecl = true;
            }
            else if (mappings[i].Kind == "param-declaration")
            {
                mappedParamOffsets.Add(mappings[i].SourceStartOffset);
            }
        }

        if (!hasCompDecl && !string.IsNullOrWhiteSpace(doc.ComponentName))
        {
            var srcSpan = !doc.ComponentNameSpan.IsEmpty ? doc.ComponentNameSpan : doc.NamespaceSpan;
            if (!srcSpan.IsEmpty)
            {
                var needle = "public partial class " + doc.ComponentName;
                var idx = projectedBuffer.Text.IndexOf(needle, StringComparison.Ordinal);
                if (idx >= 0)
                {
                    var nameProjStart = idx + "public partial class ".Length;
                    var nameProjLen = doc.ComponentName.Length;
                    mappings.Add(new ProjectedSourceMapping(
                        srcSpan.StartOffset,
                        srcSpan.Length,
                        sourceBuffer.GetRange(srcSpan.StartOffset, srcSpan.Length),
                        nameProjStart,
                        nameProjLen,
                        projectedBuffer.GetRange(nameProjStart, nameProjLen),
                        "component-declaration"));
                }
            }
        }

        for (var i = 0; i < doc.Params.Count; i++)
        {
            var p = doc.Params[i];
            var srcSpan = !p.NameSpan.IsEmpty ? p.NameSpan : p.Span;
            if (srcSpan.IsEmpty || mappedParamOffsets.Contains(srcSpan.StartOffset))
            {
                continue;
            }

            var collapsedType = p.TypeName.Replace("\r\n", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal).Replace("\r", " ", StringComparison.Ordinal);
            var propLineNeedle = $"    public {collapsedType} {p.PropertyName}";
            var idx = projectedBuffer.Text.IndexOf(propLineNeedle, StringComparison.Ordinal);
            if (idx >= 0)
            {
                var propNameProjStart = idx + $"    public {collapsedType} ".Length;
                var propNameProjLen = p.PropertyName.Length;
                mappings.Add(new ProjectedSourceMapping(
                    srcSpan.StartOffset,
                    srcSpan.Length,
                    sourceBuffer.GetRange(srcSpan.StartOffset, srcSpan.Length),
                    propNameProjStart,
                    propNameProjLen,
                    projectedBuffer.GetRange(propNameProjStart, propNameProjLen),
                    "param-declaration"));
            }
        }

        for (var i = 0; i < doc.Imports.Count; i++)
        {
            var imp = doc.Imports[i];
            if ((imp.Kind != WowImportKind.ComponentFile && imp.Kind != WowImportKind.SvgFile) ||
                !imp.IsAlias ||
                string.IsNullOrWhiteSpace(imp.Alias) ||
                imp.AliasSpan.IsEmpty ||
                imp.AliasSpan.StartOffset < 0 ||
                imp.AliasSpan.StartOffset + imp.AliasSpan.Length > sourceBuffer.Length)
            {
                continue;
            }

            var usingNeedle = $"\nusing {imp.Alias} = ";
            var idx = projectedBuffer.Text.IndexOf(usingNeedle, StringComparison.Ordinal);
            if (idx >= 0)
            {
                var aliasProjStart = idx + "\nusing ".Length;
                var aliasProjLen = imp.Alias!.Length;
                mappings.Add(new ProjectedSourceMapping(
                    imp.AliasSpan.StartOffset,
                    imp.AliasSpan.Length,
                    sourceBuffer.GetRange(imp.AliasSpan.StartOffset, imp.AliasSpan.Length),
                    aliasProjStart,
                    aliasProjLen,
                    projectedBuffer.GetRange(aliasProjStart, aliasProjLen),
                    "import-alias"));
            }
        }
    }

    private static string ClassifyKind(WowUiDocument doc, int sourceOffset)
    {
        if (!doc.ComponentNameSpan.IsEmpty &&
            sourceOffset >= doc.ComponentNameSpan.StartOffset &&
            sourceOffset <= doc.ComponentNameSpan.EndOffset)
        {
            return "component-declaration";
        }

        for (var i = 0; i < doc.Params.Count; i++)
        {
            var p = doc.Params[i];
            if (!p.NameSpan.IsEmpty && sourceOffset >= p.NameSpan.StartOffset && sourceOffset <= p.NameSpan.EndOffset)
            {
                return "param-declaration";
            }
            if (!p.Span.IsEmpty && sourceOffset >= p.Span.StartOffset && sourceOffset <= p.Span.EndOffset)
            {
                if (!p.DefaultExpressionSpan.IsEmpty &&
                    sourceOffset >= p.DefaultExpressionSpan.StartOffset &&
                    sourceOffset <= p.DefaultExpressionSpan.EndOffset)
                {
                    return "param-default";
                }
                return "param-declaration";
            }
        }

        if (!doc.ScriptSpan.IsEmpty && sourceOffset >= doc.ScriptSpan.StartOffset && sourceOffset <= doc.ScriptSpan.EndOffset)
        {
            return "script";
        }
        if (!doc.StyleSpan.IsEmpty && sourceOffset >= doc.StyleSpan.StartOffset && sourceOffset <= doc.StyleSpan.EndOffset)
        {
            return "style-token";
        }
        if (!doc.TemplateSpan.IsEmpty && sourceOffset >= doc.TemplateSpan.StartOffset && sourceOffset <= doc.TemplateSpan.EndOffset)
        {
            return "template-expression";
        }
        return "param-default";
    }

    private static bool IsExternalDirectivePath(string? directiveFilePath, string primaryKey)
    {
        if (string.IsNullOrWhiteSpace(directiveFilePath)) return false;
        var norm = WorkspaceSymbolIndex.NormalizeKey(directiveFilePath!);
        return !string.Equals(norm, primaryKey, StringComparison.OrdinalIgnoreCase);
    }

    private static int FindNextLineDefault(IncrementalTextBuffer buffer, int startLine)
    {
        for (var i = startLine; i < buffer.LineCount; i++)
        {
            if (buffer.GetLineText(i).TrimStart().StartsWith("#line default", StringComparison.Ordinal))
            {
                return i;
            }
        }
        return -1;
    }

    private static bool TryParseEnhancedLineDirective(
        string trimmed,
        out int startLine,
        out int startCol,
        out int endLine,
        out int endCol,
        out int charOffset,
        out string? filePath)
    {
        startLine = startCol = endLine = endCol = charOffset = 0;
        filePath = null;
        // Format: #line (L1, C1) - (L2, C2) offset "path"
        var rest = trimmed.Substring("#line ".Length).TrimStart();
        if (rest.Length == 0 || rest[0] != '(') return false;

        var close1 = rest.IndexOf(')');
        if (close1 < 0) return false;
        if (!TryParseIntPair(rest.Substring(1, close1 - 1), out startLine, out startCol)) return false;

        var open2 = rest.IndexOf('(', close1 + 1);
        if (open2 < 0) return false;
        var close2 = rest.IndexOf(')', open2 + 1);
        if (close2 < 0) return false;
        if (!TryParseIntPair(rest.Substring(open2 + 1, close2 - open2 - 1), out endLine, out endCol)) return false;

        var after = rest.Substring(close2 + 1).TrimStart();
        var quoteIdx = after.IndexOf('"');
        if (quoteIdx <= 0) return false;

        var offsetText = after.Substring(0, quoteIdx).Trim();
        if (!int.TryParse(offsetText, NumberStyles.Integer, CultureInfo.InvariantCulture, out charOffset))
        {
            return false;
        }

        var closeQuote = after.LastIndexOf('"');
        if (closeQuote > quoteIdx)
        {
            filePath = after.Substring(quoteIdx + 1, closeQuote - quoteIdx - 1).Replace("\\\\", "\\", StringComparison.Ordinal);
        }

        return true;
    }

    private static bool TryParseIntPair(string inner, out int a, out int b)
    {
        a = b = 0;
        var comma = inner.IndexOf(',');
        if (comma < 0) return false;
        return int.TryParse(inner.Substring(0, comma).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out a)
            && int.TryParse(inner.Substring(comma + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out b);
    }

    private static bool TryParseSimpleLineDirective(string trimmed, out int lineNumber, out string? filePath)
    {
        lineNumber = 0;
        filePath = null;
        var rest = trimmed.Substring("#line ".Length).TrimStart();
        if (rest.Length == 0 || !char.IsDigit(rest[0])) return false;

        var endDigits = 0;
        while (endDigits < rest.Length && char.IsDigit(rest[endDigits])) endDigits++;
        if (!int.TryParse(rest.AsSpan(0, endDigits), NumberStyles.Integer, CultureInfo.InvariantCulture, out lineNumber))
        {
            return false;
        }

        var quoteIdx = rest.IndexOf('"', endDigits);
        var closeQuote = rest.LastIndexOf('"');
        if (quoteIdx >= 0 && closeQuote > quoteIdx)
        {
            filePath = rest.Substring(quoteIdx + 1, closeQuote - quoteIdx - 1).Replace("\\\\", "\\", StringComparison.Ordinal);
        }

        return true;
    }
}
