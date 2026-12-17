using WowUI.Compiler.Core;

namespace WowUI.LanguageServer;

internal enum ScriptMemberKind
{
    Field = 1,
    Property = 2,
    Method = 3,
    Type = 4
}

internal sealed record IndexedParam(
    string Name,
    string TypeName,
    string? DefaultExpression,
    LspRange Range,
    LspRange NameRange);

internal sealed record IndexedScriptMember(
    string Name,
    ScriptMemberKind Kind,
    string TypeName,
    string Signature,
    LspRange Range,
    LspRange NameRange,
    string? OwnerTypeName = null,
    int StartOffset = 0,
    int EndOffset = 0);

internal sealed record IndexedCSharpType(
    string Name,
    string Kind,
    string Namespace,
    string Signature,
    string Uri,
    LspRange Range,
    LspRange NameRange,
    int BodyStartOffset,
    int BodyEndOffset,
    IReadOnlyList<string> BaseTypes,
    IReadOnlyList<IndexedScriptMember> Members);

internal sealed record IndexedLessVariable(
    string Name,
    string RawValue,
    LspRange Range,
    LspRange NameRange,
    int ScopeStartOffset,
    int ScopeEndOffset);

internal sealed record IndexedLessMixin(
    string Name,
    string ParametersRaw,
    LspRange Range,
    LspRange NameRange,
    int ScopeStartOffset,
    int ScopeEndOffset);

internal sealed record IndexedSlot(string? Name, LspRange Range);

internal sealed record IndexedLoopVariable(
    string Name,
    string SourceExpression,
    bool IsIndex,
    int ScopeStartOffset,
    int ScopeEndOffset,
    LspRange NameRange);

internal sealed class IndexedWowDocument
{
    public string Uri { get; }
    public string FilePath { get; }
    public string ComponentName { get; }
    public string Namespace { get; }
    public string FullName { get; }
    public string StyleTokenType { get; }
    public string StyleLang { get; }
    public LspRange ComponentRange { get; }
    public WowUiDocument Ast { get; }
    public IReadOnlyList<IndexedParam> Params { get; }
    public IReadOnlyList<IndexedScriptMember> ScriptMembers { get; }
    public IReadOnlyList<IndexedCSharpType> NestedTypes { get; }
    public IReadOnlyList<IndexedLessVariable> LessVariables { get; }
    public IReadOnlyList<IndexedLessMixin> LessMixins { get; }
    public IReadOnlyList<IndexedSlot> Slots { get; }
    public IReadOnlyList<IndexedLoopVariable> LoopVariables { get; }

    public IndexedWowDocument(
        string uri,
        string filePath,
        WowUiDocument ast,
        LspRange componentRange,
        IReadOnlyList<IndexedParam> @params,
        IReadOnlyList<IndexedScriptMember> scriptMembers,
        IReadOnlyList<IndexedLessVariable> lessVariables,
        IReadOnlyList<IndexedLessMixin> lessMixins,
        IReadOnlyList<IndexedSlot> slots,
        IReadOnlyList<IndexedLoopVariable> loopVariables,
        IReadOnlyList<IndexedCSharpType>? nestedTypes = null)
    {
        Uri = uri;
        FilePath = filePath;
        Ast = ast;
        ComponentName = ast.ComponentName;
        Namespace = ast.Namespace;
        FullName = string.IsNullOrEmpty(ast.Namespace) ? ast.ComponentName : $"{ast.Namespace}.{ast.ComponentName}";
        StyleTokenType = string.IsNullOrWhiteSpace(ast.StyleTokenType) ? "AliasToken" : ast.StyleTokenType!.Trim();
        StyleLang = ast.StyleLang;
        ComponentRange = componentRange;
        Params = @params;
        ScriptMembers = scriptMembers;
        NestedTypes = nestedTypes ?? [];
        LessVariables = lessVariables;
        LessMixins = lessMixins;
        Slots = slots;
        LoopVariables = loopVariables;
    }
}

/// <summary>
/// Zero-reflection workspace and per-file symbol index scanning <c>.wowui</c> files on disk and open editor buffers.
/// Indexes custom PascalCase components, <c>@param</c> declarations, <c>&lt;script&gt;</c> C# members,
/// LESS <c>@var</c> and <c>.mixin()</c> definitions, <c>&lt;slot&gt;</c> outlets, and <c>@for</c> loop variables.
/// </summary>
internal sealed class WorkspaceSymbolIndex
{
    private static readonly HashSet<string> SkippedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", ".git", ".vs", "node_modules", "artifacts", ".idea"
    };

    private static readonly HashSet<string> CSharpModifiers = new(StringComparer.Ordinal)
    {
        "public", "private", "protected", "internal", "static", "readonly", "sealed",
        "abstract", "virtual", "override", "async", "extern", "unsafe", "volatile",
        "new", "partial", "ref", "const", "required", "file"
    };

    private static readonly HashSet<string> CSharpKeywords = new(StringComparer.Ordinal)
    {
        "if", "else", "for", "foreach", "while", "do", "switch", "case", "default",
        "return", "break", "continue", "throw", "try", "catch", "finally", "using",
        "lock", "checked", "unchecked", "yield", "namespace", "get", "set", "init", "add", "remove"
    };

    private readonly Dictionary<string, IndexedWowDocument> _byKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<IndexedCSharpType>> _csTypesByName = new(StringComparer.Ordinal);
    private readonly HashSet<string> _indexedCsFiles = new(StringComparer.OrdinalIgnoreCase);
    private int _indexedCsFileCount;
    private const int MaxWorkspaceCsFiles = 600;
    private const int MaxCsFileBytes = 256 * 1024;

    public IEnumerable<IndexedWowDocument> AllDocuments => _byKey.Values;
    public IEnumerable<IndexedCSharpType> AllWorkspaceCSharpTypes
    {
        get
        {
            foreach (var list in _csTypesByName.Values)
            {
                for (var i = 0; i < list.Count; i++) yield return list[i];
            }
        }
    }

    public IndexedCSharpType? ResolveCSharpType(IndexedWowDocument? fromDoc, string rawTypeName)
    {
        var simple = StripTypeDecorators(rawTypeName);
        if (string.IsNullOrEmpty(simple)) return null;

        // 1. Prefer nested types declared in the active .wowui file
        if (fromDoc is not null)
        {
            for (var i = 0; i < fromDoc.NestedTypes.Count; i++)
            {
                if (string.Equals(fromDoc.NestedTypes[i].Name, simple, StringComparison.Ordinal))
                {
                    return fromDoc.NestedTypes[i];
                }
            }
        }

        // 2. Workspace .cs files (prefer matching namespace / @using)
        if (_csTypesByName.TryGetValue(simple, out var candidates) && candidates.Count > 0)
        {
            if (candidates.Count == 1 || fromDoc is null)
            {
                return candidates[0];
            }

            for (var i = 0; i < candidates.Count; i++)
            {
                if (string.Equals(candidates[i].Namespace, fromDoc.Namespace, StringComparison.Ordinal))
                {
                    return candidates[i];
                }
            }
            for (var i = 0; i < candidates.Count; i++)
            {
                if (fromDoc.Ast.Usings.Contains(candidates[i].Namespace))
                {
                    return candidates[i];
                }
            }
            return candidates[0];
        }

        // 3. Nested types in other open/workspace .wowui files
        foreach (var doc in _byKey.Values)
        {
            for (var i = 0; i < doc.NestedTypes.Count; i++)
            {
                if (string.Equals(doc.NestedTypes[i].Name, simple, StringComparison.Ordinal))
                {
                    return doc.NestedTypes[i];
                }
            }
        }

        return null;
    }

    internal static string StripTypeDecorators(string rawTypeName)
    {
        if (string.IsNullOrWhiteSpace(rawTypeName)) return string.Empty;
        var s = rawTypeName.Trim();
        var lt = s.IndexOf('<');
        if (lt >= 0) s = s.Substring(0, lt);
        var br = s.IndexOf('[');
        if (br >= 0) s = s.Substring(0, br);
        s = s.TrimEnd('?', ' ');
        var dot = s.LastIndexOf('.');
        if (dot >= 0 && dot + 1 < s.Length) s = s.Substring(dot + 1);
        return s.Trim();
    }

    public void ScanWorkspace(string? rootUriOrPath)
    {
        var rootPath = TryToLocalPath(rootUriOrPath);
        if (string.IsNullOrEmpty(rootPath) || !Directory.Exists(rootPath))
        {
            return;
        }

        ScanDirectory(rootPath);
    }

    public IndexedWowDocument IndexDocument(string uri, IncrementalTextBuffer buffer, WowUiDocument ast)
    {
        var filePath = TryToLocalPath(uri) ?? uri;
        var indexed = BuildIndexedDocument(uri, filePath, buffer, ast);
        _byKey[NormalizeKey(uri)] = indexed;
        return indexed;
    }

    public void RemoveDocument(string uri)
    {
        var key = NormalizeKey(uri);
        var localPath = TryToLocalPath(uri);
        if (!string.IsNullOrEmpty(localPath) && File.Exists(localPath))
        {
            // Keep workspace disk copy indexed when editor tab closes.
            try
            {
                var diskText = File.ReadAllText(localPath);
                var buf = new IncrementalTextBuffer(diskText);
                var ast = WowUiParser.Parse(localPath, diskText);
                _byKey[key] = BuildIndexedDocument(uri, localPath, buf, ast);
                return;
            }
            catch (IOException)
            {
                // Fall through to remove stale entry.
            }
        }

        _byKey.Remove(key);
    }

    public bool TryGet(string uri, out IndexedWowDocument? indexed)
        => _byKey.TryGetValue(NormalizeKey(uri), out indexed);

    public IndexedWowDocument? ResolveComponent(IndexedWowDocument fromDoc, string tagName)
    {
        if (string.IsNullOrWhiteSpace(tagName)) return null;

        // 1. Check @import aliases
        var resolvedName = tagName;
        for (var i = 0; i < fromDoc.Ast.Imports.Count; i++)
        {
            var imp = fromDoc.Ast.Imports[i];
            if (imp.IsAlias && string.Equals(imp.Alias, tagName, StringComparison.Ordinal))
            {
                resolvedName = imp.Target;
                break;
            }
        }

        // 2. Exact FullName match (e.g. WowUI.Demo.Shared.WowButton)
        foreach (var doc in _byKey.Values)
        {
            if (string.Equals(doc.FullName, resolvedName, StringComparison.Ordinal))
            {
                return doc;
            }
        }

        // 3. Same namespace as current document
        if (!resolvedName.Contains('.', StringComparison.Ordinal) && !string.IsNullOrEmpty(fromDoc.Namespace))
        {
            var sameNs = fromDoc.Namespace + "." + resolvedName;
            foreach (var doc in _byKey.Values)
            {
                if (string.Equals(doc.FullName, sameNs, StringComparison.Ordinal))
                {
                    return doc;
                }
            }
        }

        // 4. Imported namespaces (@import Ns / @using Ns)
        if (!resolvedName.Contains('.', StringComparison.Ordinal))
        {
            for (var i = 0; i < fromDoc.Ast.Imports.Count; i++)
            {
                var imp = fromDoc.Ast.Imports[i];
                if (imp.IsAlias) continue;
                var candidate = imp.Target + "." + resolvedName;
                foreach (var doc in _byKey.Values)
                {
                    if (string.Equals(doc.FullName, candidate, StringComparison.Ordinal))
                    {
                        return doc;
                    }
                }
            }

            for (var i = 0; i < fromDoc.Ast.Usings.Count; i++)
            {
                var candidate = fromDoc.Ast.Usings[i] + "." + resolvedName;
                foreach (var doc in _byKey.Values)
                {
                    if (string.Equals(doc.FullName, candidate, StringComparison.Ordinal))
                    {
                        return doc;
                    }
                }
            }
        }

        // 5. Simple component name fallback
        var simpleName = resolvedName.Contains('.', StringComparison.Ordinal)
            ? resolvedName.Substring(resolvedName.LastIndexOf('.') + 1)
            : resolvedName;

        foreach (var doc in _byKey.Values)
        {
            if (string.Equals(doc.ComponentName, simpleName, StringComparison.Ordinal))
            {
                return doc;
            }
        }

        return null;
    }

    private void ScanDirectory(string dir)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.wowui"))
            {
                try
                {
                    var uri = new Uri(Path.GetFullPath(file)).AbsoluteUri;
                    var key = NormalizeKey(uri);
                    if (_byKey.ContainsKey(key)) continue;

                    var text = File.ReadAllText(file);
                    var buffer = new IncrementalTextBuffer(text);
                    var ast = WowUiParser.Parse(file, text);
                    _byKey[key] = BuildIndexedDocument(uri, file, buffer, ast);
                }
                catch (IOException)
                {
                    // Ignore transiently locked files during workspace scan.
                }
            }

            if (_indexedCsFileCount < MaxWorkspaceCsFiles)
            {
                foreach (var csFile in Directory.EnumerateFiles(dir, "*.cs"))
                {
                    if (_indexedCsFileCount >= MaxWorkspaceCsFiles) break;
                    var fileName = Path.GetFileName(csFile);
                    if (fileName.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) ||
                        fileName.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var fullPath = Path.GetFullPath(csFile);
                    var key = fullPath.Replace('\\', '/');
                    if (!_indexedCsFiles.Add(key)) continue;

                    try
                    {
                        using var handle = File.OpenHandle(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                        if (RandomAccess.GetLength(handle) > MaxCsFileBytes) continue;
                        var text = File.ReadAllText(fullPath);
                        IndexWorkspaceCSharpFile(new Uri(fullPath).AbsoluteUri, text);
                        _indexedCsFileCount++;
                    }
                    catch (IOException)
                    {
                        // Ignore transiently locked files during workspace scan.
                    }
                }
            }

            foreach (var sub in Directory.EnumerateDirectories(dir))
            {
                var name = Path.GetFileName(sub);
                if (SkippedDirectories.Contains(name)) continue;
                ScanDirectory(sub);
            }
        }
        catch (UnauthorizedAccessException)
        {
            // Ignore unreadable directories.
        }
        catch (IOException)
        {
            // Ignore transient filesystem errors.
        }
    }

    internal static string? TryToLocalPath(string? uriOrPath)
    {
        if (string.IsNullOrWhiteSpace(uriOrPath)) return null;
        var trimmed = uriOrPath.Trim();
        if (trimmed.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            if (Uri.TryCreate(trimmed, UriKind.Absolute, out var parsed) && parsed.IsFile)
            {
                return parsed.LocalPath;
            }
            return null;
        }
        return trimmed;
    }

    private static string NormalizeKey(string uri)
    {
        var local = TryToLocalPath(uri);
        if (!string.IsNullOrEmpty(local))
        {
            return local.Replace('\\', '/');
        }
        return uri;
    }

    private static IndexedWowDocument BuildIndexedDocument(
        string uri,
        string filePath,
        IncrementalTextBuffer buffer,
        WowUiDocument ast)
    {
        var componentRange = !ast.NamespaceSpan.IsEmpty
            ? SpanToRange(buffer, ast.NamespaceSpan)
            : (ast.TemplateRoot is not null && !ast.TemplateRoot.TagSpan.IsEmpty
                ? SpanToRange(buffer, ast.TemplateRoot.TagSpan)
                : new LspRange(new LspPosition(0, 0), new LspPosition(0, 0)));

        var indexedParams = new List<IndexedParam>(ast.Params.Count);
        for (var i = 0; i < ast.Params.Count; i++)
        {
            var p = ast.Params[i];
            var fullRange = !p.Span.IsEmpty
                ? SpanToRange(buffer, p.Span)
                : new LspRange(new LspPosition(Math.Max(0, p.Line - 1), 0), new LspPosition(Math.Max(0, p.Line - 1), p.PropertyName.Length));
            var nameRange = FindIdentifierRangeWithin(buffer, p.Span, p.PropertyName) ?? fullRange;
            indexedParams.Add(new IndexedParam(p.PropertyName, p.TypeName, p.DefaultExpression, fullRange, nameRange));
        }

        var scriptMembers = new List<IndexedScriptMember>();
        var nestedTypes = new List<IndexedCSharpType>();
        ScanScriptMembers(uri, ast.Namespace, buffer, ast, scriptMembers, nestedTypes);
        var lessVars = new List<IndexedLessVariable>();
        var lessMixins = new List<IndexedLessMixin>();
        ScanLessSymbols(buffer, ast, lessVars, lessMixins);

        var slots = new List<IndexedSlot>();
        var loopVars = new List<IndexedLoopVariable>();
        CollectTemplateSymbols(buffer, ast.TemplateRootNodes, slots, loopVars);

        return new IndexedWowDocument(
            uri,
            filePath,
            ast,
            componentRange,
            indexedParams,
            scriptMembers,
            lessVars,
            lessMixins,
            slots,
            loopVars,
            nestedTypes);
    }

    private static void CollectTemplateSymbols(
        IncrementalTextBuffer buffer,
        List<WowTemplateNode> nodes,
        List<IndexedSlot> slots,
        List<IndexedLoopVariable> loopVars)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            switch (node)
            {
                case WowSlotNode slot:
                    slots.Add(new IndexedSlot(slot.Name, SpanToRange(buffer, slot.TagSpan)));
                    CollectTemplateSymbols(buffer, slot.FallbackChildren, slots, loopVars);
                    break;
                case WowTemplateElement elem:
                    if (elem.IsSlotOutlet)
                    {
                        elem.Attributes.TryGetValue("name", out var slotName);
                        slots.Add(new IndexedSlot(slotName, SpanToRange(buffer, elem.TagSpan)));
                    }
                    CollectTemplateSymbols(buffer, elem.ChildNodes, slots, loopVars);
                    break;
                case WowIfNode ifNode:
                    for (var b = 0; b < ifNode.Branches.Count; b++)
                    {
                        CollectTemplateSymbols(buffer, ifNode.Branches[b].Body, slots, loopVars);
                    }
                    break;
                case WowForNode forNode:
                    if (!string.IsNullOrEmpty(forNode.ItemVariable))
                    {
                        var itemRange = !forNode.ItemVariableSpan.IsEmpty
                            ? SpanToRange(buffer, forNode.ItemVariableSpan)
                            : SpanToRange(buffer, forNode.Span);
                        loopVars.Add(new IndexedLoopVariable(
                            forNode.ItemVariable,
                            forNode.SourceExpression,
                            IsIndex: false,
                            forNode.Span.StartOffset,
                            forNode.Span.EndOffset,
                            itemRange));
                    }
                    if (!string.IsNullOrEmpty(forNode.IndexVariable))
                    {
                        var idxRange = !forNode.IndexVariableSpan.IsEmpty
                            ? SpanToRange(buffer, forNode.IndexVariableSpan)
                            : SpanToRange(buffer, forNode.Span);
                        loopVars.Add(new IndexedLoopVariable(
                            forNode.IndexVariable!,
                            "int",
                            IsIndex: true,
                            forNode.Span.StartOffset,
                            forNode.Span.EndOffset,
                            idxRange));
                    }
                    CollectTemplateSymbols(buffer, forNode.Body, slots, loopVars);
                    break;
                case WowSwitchNode switchNode:
                    for (var c = 0; c < switchNode.Cases.Count; c++)
                    {
                        CollectTemplateSymbols(buffer, switchNode.Cases[c].Body, slots, loopVars);
                    }
                    break;
            }
        }
    }

    // =========================================================================
    // Zero-reflection <script> & workspace .cs C# member/type scanner
    // =========================================================================

    private void IndexWorkspaceCSharpFile(string uri, string source)
    {
        if (string.IsNullOrEmpty(source)) return;
        var buffer = new IncrementalTextBuffer(source);
        var ns = ExtractCSharpNamespace(source);
        var topMembers = new List<IndexedScriptMember>();
        var types = new List<IndexedCSharpType>();
        ScanCSharpRegion(uri, ns, buffer, 0, source.Length, topMembers, types, enclosingTypeName: null, depth: 0);

        for (var i = 0; i < types.Count; i++)
        {
            var t = types[i];
            if (!_csTypesByName.TryGetValue(t.Name, out var list))
            {
                list = [];
                _csTypesByName[t.Name] = list;
            }
            list.Add(t);
        }
    }

    private static string ExtractCSharpNamespace(string source)
    {
        var pos = 0;
        var end = source.Length;
        while (pos < end)
        {
            SkipCSharpTrivia(source, ref pos, end);
            if (pos >= end) break;
            if (source[pos] == '#')
            {
                while (pos < end && source[pos] != '\n') pos++;
                continue;
            }
            if (IsIdentStart(source[pos]))
            {
                var start = pos;
                while (pos < end && IsIdentPart(source[pos])) pos++;
                if (source.AsSpan(start, pos - start).SequenceEqual("namespace".AsSpan()))
                {
                    SkipCSharpTrivia(source, ref pos, end);
                    var nsStart = pos;
                    while (pos < end && (IsIdentPart(source[pos]) || source[pos] == '.')) pos++;
                    if (pos > nsStart)
                    {
                        return source.Substring(nsStart, pos - nsStart);
                    }
                }
                else if (source.AsSpan(start, pos - start).SequenceEqual("class".AsSpan()) ||
                         source.AsSpan(start, pos - start).SequenceEqual("struct".AsSpan()) ||
                         source.AsSpan(start, pos - start).SequenceEqual("interface".AsSpan()) ||
                         source.AsSpan(start, pos - start).SequenceEqual("enum".AsSpan()))
                {
                    break;
                }
                continue;
            }
            pos++;
        }
        return string.Empty;
    }

    private static void ScanScriptMembers(
        string uri,
        string ns,
        IncrementalTextBuffer buffer,
        WowUiDocument ast,
        List<IndexedScriptMember> members,
        List<IndexedCSharpType> types)
    {
        if (ast.ScriptSpan.IsEmpty || ast.ScriptSpan.Length == 0)
        {
            return;
        }

        var src = buffer.Text;
        var baseStart = ast.ScriptSpan.StartOffset;
        var end = Math.Min(ast.ScriptSpan.EndOffset, src.Length);
        ScanCSharpRegion(uri, ns, buffer, baseStart, end, members, types, enclosingTypeName: null, depth: 0);
    }

    private static void ScanCSharpRegion(
        string uri,
        string ns,
        IncrementalTextBuffer buffer,
        int baseStart,
        int end,
        List<IndexedScriptMember> members,
        List<IndexedCSharpType> types,
        string? enclosingTypeName,
        int depth)
    {
        if (depth > 4) return;
        var src = buffer.Text;
        var pos = baseStart;

        while (pos < end)
        {
            SkipCSharpTrivia(src, ref pos, end);
            if (pos >= end) break;

            // Skip preprocessor lines (#if, #pragma, #nullable, etc.)
            if (src[pos] == '#')
            {
                while (pos < end && src[pos] != '\n') pos++;
                continue;
            }

            // Skip attributes [Attr(...)]
            if (src[pos] == '[')
            {
                SkipBalanced(src, ref pos, end, '[', ']');
                continue;
            }

            if (src[pos] == ';' || src[pos] == '}')
            {
                pos++;
                continue;
            }

            var declStart = pos;
            var headerTokens = new List<(string Text, int Start, int End)>();
            var braceDepth = 0;
            var parenDepth = 0;
            var angleDepth = 0;
            var sawAssign = false;
            var sawLambdaArrow = false;
            var sawColon = false;
            var firstParenIdx = -1;
            var firstBraceIdx = -1;
            var bodyCloseIdx = -1;
            var declEnd = pos;

            while (pos < end)
            {
                SkipCSharpTrivia(src, ref pos, end);
                if (pos >= end) break;

                var c = src[pos];
                if (TrySkipCSharpStringOrChar(src, ref pos, end))
                {
                    continue;
                }

                if (braceDepth == 0 && parenDepth == 0)
                {
                    if (c == ';')
                    {
                        declEnd = pos + 1;
                        pos++;
                        break;
                    }
                    if (c == '=' && pos + 1 < end && src[pos + 1] == '>')
                    {
                        sawLambdaArrow = true;
                        pos += 2;
                        while (pos < end)
                        {
                            SkipCSharpTrivia(src, ref pos, end);
                            if (pos >= end) break;
                            if (TrySkipCSharpStringOrChar(src, ref pos, end)) continue;
                            var ch = src[pos];
                            if (ch == '{') { SkipBalanced(src, ref pos, end, '{', '}'); continue; }
                            if (ch == ';') { declEnd = pos + 1; pos++; break; }
                            pos++;
                        }
                        break;
                    }
                    if (c == '=' && !sawAssign)
                    {
                        sawAssign = true;
                        pos++;
                        continue;
                    }
                    if (c == ':' && !sawAssign)
                    {
                        sawColon = true;
                        pos++;
                        continue;
                    }
                    if (c == '{')
                    {
                        firstBraceIdx = pos;
                        SkipBalanced(src, ref pos, end, '{', '}');
                        bodyCloseIdx = pos > firstBraceIdx && src[pos - 1] == '}' ? pos - 1 : pos;

                        // If this is a block-scoped `namespace Foo { ... }`, scan inside it directly!
                        if (headerTokens.Count > 0 && headerTokens[0].Text == "namespace")
                        {
                            var blockNs = headerTokens.Count > 1
                                ? BuildCleanHeader(src, headerTokens[1].Start, firstBraceIdx)
                                : ns;
                            ScanCSharpRegion(uri, blockNs, buffer, firstBraceIdx + 1, bodyCloseIdx, members, types, enclosingTypeName, depth + 1);
                            headerTokens.Clear();
                            declEnd = pos;
                            break;
                        }

                        // Optional property initializer after { get; set; } = ...;
                        var peek = pos;
                        SkipCSharpTrivia(src, ref peek, end);
                        if (peek < end && src[peek] == '=')
                        {
                            pos = peek + 1;
                            while (pos < end)
                            {
                                SkipCSharpTrivia(src, ref pos, end);
                                if (pos >= end) break;
                                if (TrySkipCSharpStringOrChar(src, ref pos, end)) continue;
                                var ch = src[pos];
                                if (ch == '{') { SkipBalanced(src, ref pos, end, '{', '}'); continue; }
                                if (ch == ';') { pos++; break; }
                                pos++;
                            }
                        }
                        declEnd = pos;
                        break;
                    }
                    if (c == '(' && !sawAssign && !sawColon && firstParenIdx < 0)
                    {
                        firstParenIdx = pos;
                        SkipBalanced(src, ref pos, end, '(', ')');
                        continue;
                    }
                }

                if (!sawAssign && !sawColon && firstParenIdx < 0)
                {
                    if (c == '<')
                    {
                        angleDepth++;
                        pos++;
                        continue;
                    }
                    if (c == '>' && angleDepth > 0)
                    {
                        angleDepth--;
                        pos++;
                        continue;
                    }
                    if (IsIdentStart(c) && angleDepth == 0)
                    {
                        var tokStart = pos;
                        pos++;
                        while (pos < end && IsIdentPart(src[pos])) pos++;
                        var tokText = src.Substring(tokStart, pos - tokStart);
                        headerTokens.Add((tokText, tokStart, pos));
                        continue;
                    }
                }

                if (c == '{') braceDepth++;
                else if (c == '}' && braceDepth > 0) braceDepth--;
                else if (c == '(') parenDepth++;
                else if (c == ')' && parenDepth > 0) parenDepth--;

                pos++;
                declEnd = pos;
            }

            if (headerTokens.Count == 0) continue;

            // Skip top-level using/namespace directives in .cs files
            if (headerTokens[0].Text is "using" or "global" or "namespace")
            {
                continue;
            }

            // Check for type declaration: record / class / struct / enum / interface
            var typeKeywordIdx = -1;
            for (var i = 0; i < headerTokens.Count; i++)
            {
                var t = headerTokens[i].Text;
                if (t == "record" || t == "class" || t == "struct" || t == "enum" || t == "interface")
                {
                    typeKeywordIdx = i;
                    break;
                }
            }

            if (typeKeywordIdx >= 0 && typeKeywordIdx + 1 < headerTokens.Count)
            {
                var nameIdx = typeKeywordIdx + 1;
                if ((headerTokens[nameIdx].Text == "struct" || headerTokens[nameIdx].Text == "class") && nameIdx + 1 < headerTokens.Count)
                {
                    nameIdx++;
                }
                var typeTok = headerTokens[nameIdx];
                if (!CSharpKeywords.Contains(typeTok.Text))
                {
                    var headerEnd = Math.Min(declEnd, firstBraceIdx >= 0 ? firstBraceIdx : declEnd);
                    var sig = BuildCleanHeader(src, declStart, headerEnd);
                    var range = buffer.GetRange(declStart, Math.Max(1, declEnd - declStart));
                    var nameRange = buffer.GetRange(typeTok.Start, typeTok.End - typeTok.Start);
                    var baseTypes = ExtractBaseTypes(src, typeTok.End, headerEnd);
                    var typeKind = headerTokens[typeKeywordIdx].Text;

                    members.Add(new IndexedScriptMember(
                        typeTok.Text,
                        ScriptMemberKind.Type,
                        typeKind,
                        sig,
                        range,
                        nameRange,
                        OwnerTypeName: enclosingTypeName,
                        StartOffset: declStart,
                        EndOffset: declEnd));

                    var nestedMembers = new List<IndexedScriptMember>();
                    if (firstBraceIdx >= 0 && bodyCloseIdx > firstBraceIdx)
                    {
                        if (typeKind == "enum")
                        {
                            ScanEnumMembers(buffer, src, firstBraceIdx + 1, bodyCloseIdx, typeTok.Text, nestedMembers);
                        }
                        else
                        {
                            ScanCSharpRegion(uri, ns, buffer, firstBraceIdx + 1, bodyCloseIdx, nestedMembers, types, enclosingTypeName: typeTok.Text, depth: depth + 1);
                        }
                    }

                    // Primary constructor parameters on records (e.g. `public record Item(string Id, string Title);`)
                    if (typeKind == "record" && firstParenIdx >= 0 && firstParenIdx < headerEnd)
                    {
                        ScanRecordPrimaryConstructorProps(buffer, src, firstParenIdx, headerEnd, typeTok.Text, nestedMembers);
                    }

                    types.Add(new IndexedCSharpType(
                        typeTok.Text,
                        typeKind,
                        ns,
                        sig,
                        uri,
                        range,
                        nameRange,
                        BodyStartOffset: firstBraceIdx >= 0 ? firstBraceIdx : declStart,
                        BodyEndOffset: bodyCloseIdx >= 0 ? bodyCloseIdx : declEnd,
                        BaseTypes: baseTypes,
                        Members: nestedMembers));
                }
                continue;
            }

            // Pick last non-modifier token before '(' / '=' / '{' / '=>' as member name
            var nameToken = headerTokens[^1];
            if (CSharpModifiers.Contains(nameToken.Text) || CSharpKeywords.Contains(nameToken.Text))
            {
                continue;
            }

            // Constructors inside a class (`public SaveFormViewModel()`) have no return type before nameToken
            if (enclosingTypeName is not null &&
                firstParenIdx >= 0 &&
                string.Equals(nameToken.Text, enclosingTypeName, StringComparison.Ordinal))
            {
                continue;
            }

            // Extract type text before the member name
            var typeStart = declStart;
            for (var i = 0; i < headerTokens.Count - 1; i++)
            {
                if (!CSharpModifiers.Contains(headerTokens[i].Text))
                {
                    typeStart = headerTokens[i].Start;
                    break;
                }
            }
            var typeText = nameToken.Start > typeStart
                ? CollapseWhitespace(src.Substring(typeStart, nameToken.Start - typeStart))
                : "var";

            ScriptMemberKind kind;
            if (firstParenIdx >= 0)
            {
                kind = ScriptMemberKind.Method;
            }
            else if (firstBraceIdx >= 0 || sawLambdaArrow)
            {
                kind = ScriptMemberKind.Property;
            }
            else
            {
                kind = ScriptMemberKind.Field;
            }

            var sigEnd = firstBraceIdx >= 0 ? firstBraceIdx : declEnd;
            var signature = BuildCleanHeader(src, declStart, Math.Min(declEnd, sigEnd));
            members.Add(new IndexedScriptMember(
                nameToken.Text,
                kind,
                typeText,
                signature,
                buffer.GetRange(declStart, Math.Max(1, declEnd - declStart)),
                buffer.GetRange(nameToken.Start, nameToken.End - nameToken.Start),
                OwnerTypeName: enclosingTypeName,
                StartOffset: declStart,
                EndOffset: declEnd));
        }
    }

    private static List<string> ExtractBaseTypes(string src, int start, int end)
    {
        var result = new List<string>();
        var colon = -1;
        var parenDepth = 0;
        var angleDepth = 0;
        for (var i = start; i < end; i++)
        {
            var c = src[i];
            if (c == '(') parenDepth++;
            else if (c == ')' && parenDepth > 0) parenDepth--;
            else if (c == '<') angleDepth++;
            else if (c == '>' && angleDepth > 0) angleDepth--;
            else if (c == ':' && parenDepth == 0 && angleDepth == 0)
            {
                colon = i;
                break;
            }
        }
        if (colon < 0) return result;

        var pos = colon + 1;
        var segStart = pos;
        angleDepth = 0;
        parenDepth = 0;
        while (pos <= end)
        {
            var atEnd = pos == end;
            var c = atEnd ? ',' : src[pos];
            if (!atEnd && c == '<') angleDepth++;
            else if (!atEnd && c == '>' && angleDepth > 0) angleDepth--;
            else if (!atEnd && c == '(') parenDepth++;
            else if (!atEnd && c == ')' && parenDepth > 0) parenDepth--;
            else if (atEnd || (c == ',' && angleDepth == 0 && parenDepth == 0))
            {
                var raw = src.Substring(segStart, pos - segStart).Trim();
                var whereIdx = raw.IndexOf(" where ", StringComparison.Ordinal);
                if (whereIdx >= 0) raw = raw.Substring(0, whereIdx).Trim();
                var parenIdx = raw.IndexOf('(');
                if (parenIdx >= 0) raw = raw.Substring(0, parenIdx).Trim();
                if (!string.IsNullOrEmpty(raw))
                {
                    result.Add(raw);
                }
                segStart = pos + 1;
            }
            pos++;
        }
        return result;
    }

    private static void ScanEnumMembers(
        IncrementalTextBuffer buffer,
        string src,
        int start,
        int end,
        string enumName,
        List<IndexedScriptMember> members)
    {
        var pos = start;
        while (pos < end)
        {
            SkipCSharpTrivia(src, ref pos, end);
            if (pos >= end) break;
            if (src[pos] == '[') { SkipBalanced(src, ref pos, end, '[', ']'); continue; }
            if (IsIdentStart(src[pos]))
            {
                var nStart = pos;
                while (pos < end && IsIdentPart(src[pos])) pos++;
                var name = src.Substring(nStart, pos - nStart);
                var range = buffer.GetRange(nStart, pos - nStart);
                members.Add(new IndexedScriptMember(
                    name,
                    ScriptMemberKind.Field,
                    enumName,
                    $"{enumName}.{name}",
                    range,
                    range,
                    OwnerTypeName: enumName,
                    StartOffset: nStart,
                    EndOffset: pos));
                while (pos < end && src[pos] != ',') pos++;
                if (pos < end) pos++;
                continue;
            }
            pos++;
        }
    }

    private static void ScanRecordPrimaryConstructorProps(
        IncrementalTextBuffer buffer,
        string src,
        int parenStart,
        int headerEnd,
        string recordName,
        List<IndexedScriptMember> members)
    {
        var pos = parenStart + 1;
        var depth = 1;
        var segStart = pos;
        while (pos < headerEnd && depth > 0)
        {
            var c = src[pos];
            if (c == '(') depth++;
            else if (c == ')')
            {
                depth--;
                if (depth == 0)
                {
                    TryAddParamAsProperty(buffer, src, segStart, pos, recordName, members);
                    break;
                }
            }
            else if (c == ',' && depth == 1)
            {
                TryAddParamAsProperty(buffer, src, segStart, pos, recordName, members);
                segStart = pos + 1;
            }
            pos++;
        }
    }

    private static void TryAddParamAsProperty(
        IncrementalTextBuffer buffer,
        string src,
        int start,
        int end,
        string recordName,
        List<IndexedScriptMember> members)
    {
        var raw = src.Substring(start, Math.Max(0, end - start));
        var eq = raw.IndexOf('=');
        if (eq >= 0) raw = raw.Substring(0, eq);
        raw = raw.Trim();
        var lastSpace = raw.LastIndexOfAny([' ', '\t', '\r', '\n']);
        if (lastSpace <= 0 || lastSpace + 1 >= raw.Length) return;
        var typeText = CollapseWhitespace(raw.Substring(0, lastSpace));
        var name = raw.Substring(lastSpace + 1).Trim();
        if (name.Length == 0 || !IsIdentStart(name[0])) return;
        var r = buffer.GetRange(start, Math.Max(1, end - start));
        members.Add(new IndexedScriptMember(
            name,
            ScriptMemberKind.Property,
            typeText,
            $"{typeText} {name} {{ get; init; }}",
            r,
            r,
            OwnerTypeName: recordName,
            StartOffset: start,
            EndOffset: end));
    }

    // =========================================================================
    // Zero-reflection LESS @var & .mixin() scanner
    // =========================================================================

    private static void ScanLessSymbols(
        IncrementalTextBuffer buffer,
        WowUiDocument ast,
        List<IndexedLessVariable> vars,
        List<IndexedLessMixin> mixins)
    {
        if (ast.StyleSpan.IsEmpty || ast.StyleSpan.Length == 0)
        {
            return;
        }

        var src = buffer.Text;
        var styleStart = ast.StyleSpan.StartOffset;
        var styleEnd = Math.Min(ast.StyleSpan.EndOffset, src.Length);
        var scopeStack = new Stack<int>();
        scopeStack.Push(styleStart);

        // Pre-compute matching brace ends for every '{' so each symbol carries its exact lexical scope.
        var braceEnds = ComputeBraceEndMap(src, styleStart, styleEnd);

        var pos = styleStart;
        while (pos < styleEnd)
        {
            SkipStyleTrivia(src, styleStart, ref pos, styleEnd);
            if (pos >= styleEnd) break;

            if (TrySkipCssUrl(src, styleStart, ref pos, styleEnd))
            {
                continue;
            }

            var c = src[pos];
            if (c == '{')
            {
                scopeStack.Push(pos);
                pos++;
                continue;
            }
            if (c == '}')
            {
                if (scopeStack.Count > 1) scopeStack.Pop();
                pos++;
                continue;
            }

            var currentScopeStart = scopeStack.Peek();
            var currentScopeEnd = currentScopeStart == styleStart
                ? styleEnd
                : (braceEnds.TryGetValue(currentScopeStart, out var mappedEnd) ? mappedEnd : styleEnd);

            // LESS variable declaration: @var-name: value;
            if (c == '@' && pos + 1 < styleEnd && IsLessIdentStart(src[pos + 1]))
            {
                var nameStart = pos;
                pos++;
                while (pos < styleEnd && IsLessIdentPart(src[pos])) pos++;
                var nameEnd = pos;
                var varName = src.Substring(nameStart, nameEnd - nameStart);

                var look = pos;
                while (look < styleEnd && (src[look] == ' ' || src[look] == '\t')) look++;
                if (look < styleEnd && src[look] == ':')
                {
                    var valStart = look + 1;
                    pos = valStart;
                    var braceDepth = 0;
                    var parenDepth = 0;
                    while (pos < styleEnd)
                    {
                        var ch = src[pos];
                        if (ch == '"' || ch == '\'') { SkipQuoted(src, ref pos, styleEnd); continue; }
                        if (ch == '{') braceDepth++;
                        else if (ch == '}' && braceDepth > 0) braceDepth--;
                        else if (ch == '(') parenDepth++;
                        else if (ch == ')' && parenDepth > 0) parenDepth--;
                        else if (ch == ';' && braceDepth == 0 && parenDepth == 0)
                        {
                            break;
                        }
                        else if (ch == '}' && braceDepth == 0 && parenDepth == 0)
                        {
                            break;
                        }
                        pos++;
                    }
                    var valEnd = pos;
                    var rawVal = src.Substring(valStart, Math.Max(0, valEnd - valStart)).Trim();
                    var fullEnd = (pos < styleEnd && src[pos] == ';') ? pos + 1 : pos;
                    vars.Add(new IndexedLessVariable(
                        varName,
                        rawVal,
                        buffer.GetRange(nameStart, Math.Max(1, fullEnd - nameStart)),
                        buffer.GetRange(nameStart, nameEnd - nameStart),
                        currentScopeStart,
                        currentScopeEnd));
                    if (pos < styleEnd && src[pos] == ';') pos++;
                    continue;
                }
            }

            // LESS mixin definition: .mixin-name(@a, @b: 10px) { ... }
            if (c == '.' && pos + 1 < styleEnd && IsLessIdentStart(src[pos + 1]))
            {
                var nameStart = pos;
                pos++;
                while (pos < styleEnd && IsLessIdentPart(src[pos])) pos++;
                var nameEnd = pos;
                var mixinName = src.Substring(nameStart, nameEnd - nameStart);

                var look = pos;
                while (look < styleEnd && (src[look] == ' ' || src[look] == '\t')) look++;
                if (look < styleEnd && src[look] == '(')
                {
                    var paramsStart = look + 1;
                    var afterParens = look;
                    SkipBalanced(src, ref afterParens, styleEnd, '(', ')');
                    var paramsEnd = Math.Max(paramsStart, afterParens - 1);
                    var afterWs = afterParens;
                    SkipStyleTrivia(src, styleStart, ref afterWs, styleEnd);
                    if (afterWs < styleEnd && src[afterWs] == '{')
                    {
                        var paramsRaw = src.Substring(paramsStart, paramsEnd - paramsStart).Trim();
                        var mixinEnd = braceEnds.TryGetValue(afterWs, out var mEnd) ? mEnd + 1 : afterWs + 1;
                        mixins.Add(new IndexedLessMixin(
                            mixinName,
                            paramsRaw,
                            buffer.GetRange(nameStart, Math.Max(1, mixinEnd - nameStart)),
                            buffer.GetRange(nameStart, nameEnd - nameStart),
                            currentScopeStart,
                            currentScopeEnd));
                        pos = afterWs;
                        continue;
                    }
                }
                continue;
            }

            if (c == '"' || c == '\'')
            {
                SkipQuoted(src, ref pos, styleEnd);
                continue;
            }

            pos++;
        }
    }

    private static Dictionary<int, int> ComputeBraceEndMap(string src, int start, int end)
    {
        var map = new Dictionary<int, int>();
        var stack = new Stack<int>();
        var pos = start;
        while (pos < end)
        {
            if (TrySkipCssUrl(src, start, ref pos, end))
            {
                continue;
            }
            var c = src[pos];
            if (c == '/' && pos + 1 < end && src[pos + 1] == '/' && (pos == start || src[pos - 1] != ':'))
            {
                while (pos < end && src[pos] != '\n') pos++;
                continue;
            }
            if (c == '/' && pos + 1 < end && src[pos + 1] == '*')
            {
                pos += 2;
                while (pos + 1 < end && !(src[pos] == '*' && src[pos + 1] == '/')) pos++;
                pos = Math.Min(end, pos + 2);
                continue;
            }
            if (c == '"' || c == '\'')
            {
                SkipQuoted(src, ref pos, end);
                continue;
            }
            if (c == '{')
            {
                stack.Push(pos);
            }
            else if (c == '}' && stack.Count > 0)
            {
                map[stack.Pop()] = pos;
            }
            pos++;
        }
        return map;
    }

    private static LspRange SpanToRange(IncrementalTextBuffer buffer, WowSourceSpan span)
        => buffer.GetRange(span.StartOffset, span.Length);

    private static LspRange? FindIdentifierRangeWithin(IncrementalTextBuffer buffer, WowSourceSpan span, string ident)
    {
        if (span.IsEmpty || string.IsNullOrEmpty(ident)) return null;
        var text = buffer.Text;
        var start = Math.Min(span.StartOffset, text.Length);
        var len = Math.Min(span.Length, text.Length - start);
        if (len <= 0) return null;

        var slice = text.Substring(start, len);
        var idx = slice.IndexOf(ident, StringComparison.Ordinal);
        while (idx >= 0)
        {
            var beforeOk = idx == 0 || !IsIdentPart(slice[idx - 1]);
            var afterIdx = idx + ident.Length;
            var afterOk = afterIdx >= slice.Length || !IsIdentPart(slice[afterIdx]);
            if (beforeOk && afterOk)
            {
                return buffer.GetRange(start + idx, ident.Length);
            }
            idx = slice.IndexOf(ident, idx + 1, StringComparison.Ordinal);
        }

        return null;
    }

    private static void SkipCSharpTrivia(string src, ref int pos, int end)
    {
        while (pos < end)
        {
            var c = src[pos];
            if (char.IsWhiteSpace(c)) { pos++; continue; }
            if (c == '/' && pos + 1 < end && src[pos + 1] == '/')
            {
                pos += 2;
                while (pos < end && src[pos] != '\n') pos++;
                continue;
            }
            if (c == '/' && pos + 1 < end && src[pos + 1] == '*')
            {
                pos += 2;
                while (pos + 1 < end && !(src[pos] == '*' && src[pos + 1] == '/')) pos++;
                pos = Math.Min(end, pos + 2);
                continue;
            }
            break;
        }
    }

    private static void SkipStyleTrivia(string src, int start, ref int pos, int end)
    {
        while (pos < end)
        {
            var c = src[pos];
            if (char.IsWhiteSpace(c)) { pos++; continue; }
            if (c == '/' && pos + 1 < end && src[pos + 1] == '/' && (pos == start || src[pos - 1] != ':'))
            {
                pos += 2;
                while (pos < end && src[pos] != '\n') pos++;
                continue;
            }
            if (c == '/' && pos + 1 < end && src[pos + 1] == '*')
            {
                pos += 2;
                while (pos + 1 < end && !(src[pos] == '*' && src[pos + 1] == '/')) pos++;
                pos = Math.Min(end, pos + 2);
                continue;
            }
            break;
        }
    }

    private static bool TrySkipCssUrl(string src, int start, ref int pos, int end)
    {
        // Match unquoted/quoted CSS url(...) so embedded https:// or protocol-relative // is never treated as a comment.
        if (pos + 4 > end) return false;
        if (pos > start && IsLessIdentPart(src[pos - 1])) return false;
        if ((src[pos] != 'u' && src[pos] != 'U') ||
            (src[pos + 1] != 'r' && src[pos + 1] != 'R') ||
            (src[pos + 2] != 'l' && src[pos + 2] != 'L'))
        {
            return false;
        }

        var look = pos + 3;
        while (look < end && (src[look] == ' ' || src[look] == '\t')) look++;
        if (look >= end || src[look] != '(') return false;

        pos = look + 1;
        while (pos < end)
        {
            var ch = src[pos];
            if (ch == '"' || ch == '\'')
            {
                SkipQuoted(src, ref pos, end);
                continue;
            }
            if (ch == ')')
            {
                pos++;
                return true;
            }
            pos++;
        }
        return true;
    }

    private static bool TrySkipCSharpStringOrChar(string src, ref int pos, int end)
    {
        if (pos >= end) return false;
        var c = src[pos];

        // Char literal
        if (c == '\'')
        {
            pos++;
            while (pos < end)
            {
                if (src[pos] == '\\' && pos + 1 < end) { pos += 2; continue; }
                if (src[pos] == '\'') { pos++; return true; }
                pos++;
            }
            return true;
        }

        // Prefix check for verbatim (@"...", @$"...", $@"...") and raw ($"""...""", """...""")
        var p = pos;
        var dollarCount = 0;
        var isVerbatim = false;
        while (p < end && (src[p] == '$' || src[p] == '@'))
        {
            if (src[p] == '$') dollarCount++;
            else if (src[p] == '@') isVerbatim = true;
            p++;
        }

        if (p >= end || src[p] != '"')
        {
            return false;
        }

        // Raw string literal: 3 or more consecutive opening quotes (cannot combine with @)
        if (!isVerbatim && p + 2 < end && src[p + 1] == '"' && src[p + 2] == '"')
        {
            var quoteCount = 0;
            while (p < end && src[p] == '"') { quoteCount++; p++; }
            while (p < end)
            {
                if (src[p] == '"')
                {
                    var run = 0;
                    while (p + run < end && src[p + run] == '"') run++;
                    p += run;
                    if (run >= quoteCount)
                    {
                        pos = p;
                        return true;
                    }
                    continue;
                }
                p++;
            }
            pos = end;
            return true;
        }

        // Verbatim string literal: "" is escaped quote, \ is literal
        if (isVerbatim)
        {
            p++; // skip opening '"'
            while (p < end)
            {
                if (src[p] == '"')
                {
                    if (p + 1 < end && src[p + 1] == '"')
                    {
                        p += 2;
                        continue;
                    }
                    pos = p + 1;
                    return true;
                }
                p++;
            }
            pos = end;
            return true;
        }

        // Regular or single-line interpolated string literal
        _ = dollarCount;
        p++; // skip opening '"'
        while (p < end)
        {
            if (src[p] == '\\' && p + 1 < end) { p += 2; continue; }
            if (src[p] == '"') { pos = p + 1; return true; }
            p++;
        }
        pos = end;
        return true;
    }

    private static void SkipQuoted(string src, ref int pos, int end)
    {
        var q = src[pos];
        pos++;
        while (pos < end)
        {
            if (src[pos] == '\\' && pos + 1 < end) { pos += 2; continue; }
            if (src[pos] == q) { pos++; return; }
            pos++;
        }
    }

    private static void SkipBalanced(string src, ref int pos, int end, char open, char close)
    {
        var depth = 0;
        while (pos < end)
        {
            if (TrySkipCSharpStringOrChar(src, ref pos, end)) continue;
            var c = src[pos];
            if (c == '/' && pos + 1 < end && (src[pos + 1] == '/' || src[pos + 1] == '*'))
            {
                SkipCSharpTrivia(src, ref pos, end);
                continue;
            }
            if (c == open) depth++;
            else if (c == close)
            {
                depth--;
                pos++;
                if (depth <= 0) return;
                continue;
            }
            pos++;
        }
    }

    private static string BuildCleanHeader(string src, int start, int end)
    {
        var raw = src.Substring(start, Math.Max(0, end - start));
        var collapsed = CollapseWhitespace(raw);
        return collapsed.Length > 120 ? string.Concat(collapsed.AsSpan(0, 117), "...") : collapsed;
    }

    private static string CollapseWhitespace(string raw)
    {
        var chars = new char[raw.Length];
        var len = 0;
        var inWs = false;
        for (var i = 0; i < raw.Length; i++)
        {
            var c = raw[i];
            if (char.IsWhiteSpace(c))
            {
                if (len > 0 && !inWs)
                {
                    chars[len++] = ' ';
                    inWs = true;
                }
            }
            else
            {
                chars[len++] = c;
                inWs = false;
            }
        }
        if (len > 0 && chars[len - 1] == ' ') len--;
        return new string(chars, 0, len);
    }

    internal static bool IsIdentStart(char c) => char.IsLetter(c) || c == '_';
    internal static bool IsIdentPart(char c) => char.IsLetterOrDigit(c) || c == '_';
    internal static bool IsLessIdentStart(char c) => char.IsLetter(c) || c == '_' || c == '-';
    internal static bool IsLessIdentPart(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '-';
}
