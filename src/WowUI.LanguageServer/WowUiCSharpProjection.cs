using System.Globalization;
using System.Text;
using WowUI.Compiler.Core;

namespace WowUI.LanguageServer;

/// <summary>
/// Virtual C# projection of a <c>.wowui</c> component with a deterministic bidirectional UTF-16 source map
/// linking <c>&lt;script&gt;</c> code, <c>@param</c> defaults, template <c>{expr}</c> / control-flow expressions,
/// and <c>&lt;style&gt;</c> <c>{token.*}</c> expressions to the emitted <c>.g.cs</c> document.
/// </summary>
public sealed class WowUiProjectedDocument
{
    private readonly IncrementalTextBuffer _sourceBuffer;
    private readonly IncrementalTextBuffer _projectedBuffer;

    /// <summary>Original <c>.wowui</c> document URI.</summary>
    public string SourceUri { get; }

    /// <summary>Deterministic virtual C# projection URI (<c>&lt;sourceUri&gt;.g.cs</c>).</summary>
    public string ProjectedUri { get; }

    /// <summary>Document version matching the source buffer.</summary>
    public int Version { get; }

    /// <summary>Projected deterministic C# source code emitted via <see cref="WowUiCodeEmitter"/>.</summary>
    public string Code => _projectedBuffer.Text;

    /// <summary>Ordered bidirectional UTF-16 source mappings between <c>.wowui</c> and projected <c>.g.cs</c>.</summary>
    public IReadOnlyList<ProjectedSourceMapping> Mappings { get; }

    internal WowUiProjectedDocument(
        string sourceUri,
        string projectedUri,
        int version,
        IncrementalTextBuffer sourceBuffer,
        IncrementalTextBuffer projectedBuffer,
        IReadOnlyList<ProjectedSourceMapping> mappings)
    {
        SourceUri = sourceUri;
        ProjectedUri = projectedUri;
        Version = version;
        _sourceBuffer = sourceBuffer;
        _projectedBuffer = projectedBuffer;
        Mappings = mappings;
    }

    /// <summary>Maps a 0-based UTF-16 offset in the <c>.wowui</c> source to its corresponding offset and position in the projected C# file.</summary>
    public bool TryMapSourceToProjected(int sourceOffset, out int projectedOffset, out LspPosition projectedPosition)
    {
        for (var i = 0; i < Mappings.Count; i++)
        {
            var m = Mappings[i];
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
                sourcePosition = _sourceBuffer.GetPosition(sourceOffset);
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

    /// <summary>Converts this projection into the wire DTO returned by <c>wowui/projectedDocument</c>.</summary>
    public ProjectedDocumentResult ToResult()
        => new(SourceUri, ProjectedUri, Version, Code, Mappings);
}

/// <summary>
/// Builds deterministic <see cref="WowUiProjectedDocument"/> instances for Roslyn C# projection hosts
/// (VS Code C# Dev Kit / Visual Studio Roslyn) using <see cref="WowUiCodeEmitter"/> with zero reflection.
/// </summary>
public static class WowUiCSharpProjection
{
    /// <summary>Projects a parsed <c>.wowui</c> document into C# and computes its bidirectional UTF-16 source map.</summary>
    public static WowUiProjectedDocument Project(string sourceUri, IncrementalTextBuffer sourceBuffer, WowUiDocument doc)
    {
        ArgumentNullException.ThrowIfNull(sourceBuffer);
        ArgumentNullException.ThrowIfNull(doc);

        var code = doc.TemplateRoot is not null
            ? WowUiCodeEmitter.EmitComponentCode(doc)
            : EmitFallbackSkeleton(doc);

        var projectedBuffer = new IncrementalTextBuffer(code, sourceBuffer.Version);
        var mappings = ExtractMappings(sourceBuffer, projectedBuffer, doc);
        var projectedUri = sourceUri.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
            ? sourceUri
            : sourceUri + ".g.cs";

        return new WowUiProjectedDocument(sourceUri, projectedUri, sourceBuffer.Version, sourceBuffer, projectedBuffer, mappings);
    }

    private static List<ProjectedSourceMapping> ExtractMappings(
        IncrementalTextBuffer sourceBuffer,
        IncrementalTextBuffer projectedBuffer,
        WowUiDocument doc)
    {
        var mappings = new List<ProjectedSourceMapping>(16);
        var lineCount = projectedBuffer.LineCount;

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
            if (TryParseEnhancedLineDirective(trimmed, out var sLine, out var sCol, out var eLine, out var eCol, out var charOffset))
            {
                var defaultIdx = FindNextLineDefault(projectedBuffer, lineIdx + 1);
                if (defaultIdx <= lineIdx + 1)
                {
                    continue;
                }

                var projStartLine = lineIdx + 1;
                var projEndLine = defaultIdx - 1;

                if (sLine == eLine && projStartLine == projEndLine)
                {
                    var srcStart = sourceBuffer.GetOffset(new LspPosition(sLine - 1, sCol - 1));
                    var srcEnd = sourceBuffer.GetOffset(new LspPosition(eLine - 1, eCol - 1));
                    var srcLen = Math.Max(0, srcEnd - srcStart);
                    var srcText = srcLen > 0 ? sourceBuffer.Text.Substring(srcStart, srcLen) : string.Empty;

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
                        mappings.Add(new ProjectedSourceMapping(
                            srcStart,
                            srcLen,
                            sourceBuffer.GetRange(srcStart, srcLen),
                            projStart,
                            projLen,
                            projectedBuffer.GetRange(projStart, projLen),
                            ClassifyKind(doc, srcStart)));
                    }
                }
                else
                {
                    var mappedLines = projEndLine - projStartLine + 1;
                    for (var k = 0; k < mappedLines; k++)
                    {
                        var srcLine0 = (sLine - 1) + k;
                        if (srcLine0 < 0 || srcLine0 >= sourceBuffer.LineCount) break;

                        var srcColStart = k == 0 ? Math.Max(0, sCol - 1) : 0;
                        var srcLineLen = sourceBuffer.GetLineLength(srcLine0);
                        var srcColEnd = (k == mappedLines - 1 && srcLine0 == eLine - 1)
                            ? Math.Min(Math.Max(srcColStart, eCol - 1), srcLineLen)
                            : srcLineLen;
                        var srcStart = sourceBuffer.GetLineStartOffset(srcLine0) + Math.Min(srcColStart, srcLineLen);
                        var srcLen = Math.Max(0, srcColEnd - srcColStart);

                        var pLine0 = projStartLine + k;
                        var pLineLen = projectedBuffer.GetLineLength(pLine0);
                        var pColStart = k == 0 ? Math.Min(Math.Max(0, charOffset), pLineLen) : 0;
                        var pStart = projectedBuffer.GetLineStartOffset(pLine0) + pColStart;
                        var pLen = Math.Max(0, pLineLen - pColStart);

                        if (srcLen > 0 && pLen > 0)
                        {
                            mappings.Add(new ProjectedSourceMapping(
                                srcStart,
                                srcLen,
                                sourceBuffer.GetRange(srcStart, srcLen),
                                pStart,
                                pLen,
                                projectedBuffer.GetRange(pStart, pLen),
                                ClassifyKind(doc, srcStart)));
                        }
                    }
                }

                lineIdx = defaultIdx;
                continue;
            }

            // Standard #line <lineNumber> "file" (emitted for <script> block)
            if (TryParseSimpleLineDirective(trimmed, out var scriptLine1))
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

    private static string ClassifyKind(WowUiDocument doc, int sourceOffset)
    {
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
        out int charOffset)
    {
        startLine = startCol = endLine = endCol = charOffset = 0;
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
        return int.TryParse(offsetText, NumberStyles.Integer, CultureInfo.InvariantCulture, out charOffset);
    }

    private static bool TryParseIntPair(string inner, out int a, out int b)
    {
        a = b = 0;
        var comma = inner.IndexOf(',');
        if (comma < 0) return false;
        return int.TryParse(inner.Substring(0, comma).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out a)
            && int.TryParse(inner.Substring(comma + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out b);
    }

    private static bool TryParseSimpleLineDirective(string trimmed, out int lineNumber)
    {
        lineNumber = 0;
        var rest = trimmed.Substring("#line ".Length).TrimStart();
        if (rest.Length == 0 || !char.IsDigit(rest[0])) return false;

        var endDigits = 0;
        while (endDigits < rest.Length && char.IsDigit(rest[endDigits])) endDigits++;
        return int.TryParse(rest.AsSpan(0, endDigits), NumberStyles.Integer, CultureInfo.InvariantCulture, out lineNumber);
    }

    private static string EmitFallbackSkeleton(WowUiDocument doc)
    {
        var sb = new StringBuilder(1024);
        sb.Append("// <auto-generated />\n");
        sb.Append("#nullable enable\n");
        sb.Append("using System;\n");
        sb.Append("using WowUI.Core;\n");
        sb.Append("using WowUI.Reactive;\n");
        sb.Append("using WowUI.Style;\n");
        for (var i = 0; i < doc.Usings.Count; i++)
        {
            sb.Append("using ").Append(doc.Usings[i]).Append(";\n");
        }
        for (var i = 0; i < doc.Imports.Count; i++)
        {
            var imp = doc.Imports[i];
            sb.Append("using ").Append(imp.IsAlias ? $"{imp.Alias} = {imp.Target}" : imp.Target).Append(";\n");
        }
        sb.Append('\n');
        sb.Append("namespace ").Append(doc.Namespace).Append(";\n\n");
        var baseType = !string.IsNullOrWhiteSpace(doc.BaseType) ? doc.BaseType!.Trim() : "WowComponent";
        sb.Append("public partial class ").Append(doc.ComponentName);
        if (doc.TypeParams.Count > 0)
        {
            sb.Append('<');
            for (var i = 0; i < doc.TypeParams.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(doc.TypeParams[i].Name);
            }
            sb.Append('>');
        }
        sb.Append(" : ").Append(baseType).Append('\n');
        for (var i = 0; i < doc.TypeParams.Count; i++)
        {
            var constraint = doc.TypeParams[i].ConstraintClause;
            if (!string.IsNullOrWhiteSpace(constraint))
            {
                sb.Append("    ").Append(constraint!.Trim()).Append('\n');
            }
        }
        sb.Append("{\n");

        for (var i = 0; i < doc.Params.Count; i++)
        {
            var p = doc.Params[i];
            sb.Append("    public ").Append(p.TypeName).Append(' ').Append(p.PropertyName).Append(" { get; set; }");
            if (!string.IsNullOrEmpty(p.DefaultExpression) && !p.DefaultExpressionSpan.IsEmpty)
            {
                var sp = p.DefaultExpressionSpan;
                sb.Append(" =\n#line (").Append(sp.StartLine).Append(", ").Append(sp.StartColumn)
                  .Append(") - (").Append(sp.EndLine).Append(", ").Append(sp.EndColumn)
                  .Append(") 8 \"").Append(doc.FilePath.Replace("\\", "\\\\")).Append("\"\n        ")
                  .Append(p.DefaultExpression!.Replace("\r\n", "\n"))
                  .Append("\n#line default\n        ;");
            }
            sb.Append('\n');
        }

        if (!string.IsNullOrWhiteSpace(doc.ScriptCode))
        {
            sb.Append("    #line ").Append(doc.ScriptStartLine).Append(" \"")
              .Append(doc.FilePath.Replace("\\", "\\\\")).Append("\"\n");
            sb.Append(doc.ScriptCode.Replace("\r\n", "\n")).Append('\n');
            sb.Append("    #line default\n");
        }

        sb.Append("    protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables) => NodeId.None;\n");
        sb.Append("}\n");
        return sb.ToString();
    }
}
