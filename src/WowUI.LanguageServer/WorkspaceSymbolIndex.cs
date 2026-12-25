using System.Globalization;
using System.Text;
using WowUI.Compiler.Core;

namespace WowUI.LanguageServer;

internal enum ScriptMemberKind
{
    Field = 1,
    Property = 2,
    Method = 3,
    Type = 4
}

internal enum ComponentKind
{
    WowUi = 0,
    PureCSharp = 1,
    MixedPartial = 2,
    SvgAsset = 3
}

internal enum ComponentResolutionStatus
{
    Resolved = 0,
    NotFound = 1,
    PathImportFailed = 2,
    Ambiguous = 3
}

internal sealed record IndexedParam(
    string Name,
    string TypeName,
    string? DefaultExpression,
    LspRange Range,
    LspRange NameRange,
    LspRange? TypeRange = null);

internal sealed record IndexedScriptMember(
    string Name,
    ScriptMemberKind Kind,
    string TypeName,
    string Signature,
    LspRange Range,
    LspRange NameRange,
    string? OwnerTypeName = null,
    int StartOffset = 0,
    int EndOffset = 0,
    bool IsPublic = false,
    bool IsStatic = false,
    bool IsWritable = false,
    bool IsReadOnlyProperty = false,
    string? DefaultExpression = null,
    string? SourceUri = null);

internal sealed record IndexedSlot(string? Name, LspRange Range, string? SourceUri = null);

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
    IReadOnlyList<IndexedScriptMember> Members,
    bool IsAbstract = false,
    bool IsStatic = false,
    bool IsPartial = false,
    int TypeParamCount = 0,
    bool HasExplicitConstructors = false,
    bool HasPublicParameterlessConstructor = true,
    IReadOnlyList<IndexedSlot>? StaticSlots = null,
    bool HasDefaultSlot = false,
    bool HasDynamicSlots = false,
    bool IsMetadata = false,
    bool HasKnownSlotMetadata = true);

internal sealed record IndexedCSharpFile(
    string Uri,
    string OriginalPath,
    string NormalizedPath,
    string SourceText,
    string Namespace,
    IReadOnlyList<string> Usings,
    IReadOnlyDictionary<string, string> UsingAliases,
    IReadOnlyList<IndexedCSharpType> Types,
    bool IsOpenBuffer,
    bool IsMetadataAssembly = false);

internal sealed record IndexedStyleFile(
    string Uri,
    string OriginalPath,
    string NormalizedPath,
    string Lang,
    string SourceText,
    bool IsOpenBuffer,
    IReadOnlyList<IndexedLessVariable> LessVariables,
    IReadOnlyList<IndexedLessMixin> LessMixins);

internal sealed record IndexedSvgDocument(
    string Uri,
    string FilePath,
    string NormalizedPath,
    string SourceText,
    bool IsOpenBuffer,
    SvgAssetDocument Document,
    string DerivedExportName,
    string GeneratedFullTypeName);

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

internal sealed record IndexedLoopVariable(
    string Name,
    string SourceExpression,
    bool IsIndex,
    int ScopeStartOffset,
    int ScopeEndOffset,
    LspRange NameRange);

internal sealed record ComponentContractMember(
    string Name,
    string TypeName,
    bool IsNullable,
    bool IsWritable,
    bool IsEventDelegate,
    bool IsAsyncDelegate,
    bool IsSyncActionDelegate,
    string? DefaultExpression,
    string SourceUri,
    LspRange Range,
    LspRange NameRange,
    bool IsFromParam = false);

internal sealed class ComponentContract
{
    public ComponentKind Kind { get; }
    public string Name { get; }
    public string Namespace { get; }
    public string FullName { get; }
    public string PrimaryUri { get; }
    public LspRange PrimaryRange { get; }
    public LspRange DeclarationNameRange { get; }
    public IReadOnlyList<string> AllSourceUris { get; }
    public bool HasParameterlessConstructor { get; }
    public bool IsGeneric { get; }
    public int TypeParamCount { get; }
    public IReadOnlyList<ComponentContractMember> Parameters { get; }
    public IReadOnlyList<ComponentContractMember> ReadOnlyProperties { get; }
    public IReadOnlyList<IndexedScriptMember> CodeBehindMembers { get; }
    public IReadOnlyList<IndexedSlot> StaticSlots { get; }
    public bool HasDefaultSlot { get; }
    public bool HasDynamicSlots { get; }
    public IndexedWowDocument? WowDocument { get; private set; }
    public IReadOnlyList<IndexedCSharpType> PartialCSharpTypes { get; }
    public IndexedSvgDocument? SvgDocument { get; }

    internal void UpdateWowDocument(IndexedWowDocument document)
    {
        WowDocument = document;
    }

    public ComponentContract(
        ComponentKind kind,
        string name,
        string @namespace,
        string primaryUri,
        LspRange primaryRange,
        LspRange declarationNameRange,
        IReadOnlyList<string> allSourceUris,
        bool hasParameterlessConstructor,
        int typeParamCount,
        IReadOnlyList<ComponentContractMember> parameters,
        IReadOnlyList<ComponentContractMember> readOnlyProperties,
        IReadOnlyList<IndexedScriptMember> codeBehindMembers,
        IReadOnlyList<IndexedSlot> staticSlots,
        bool hasDefaultSlot,
        bool hasDynamicSlots,
        IndexedWowDocument? wowDocument,
        IReadOnlyList<IndexedCSharpType> partialCSharpTypes,
        IndexedSvgDocument? svgDocument = null,
        string? fullNameOverride = null)
    {
        Kind = kind;
        Name = name;
        Namespace = @namespace;
        FullName = !string.IsNullOrEmpty(fullNameOverride)
            ? fullNameOverride
            : (string.IsNullOrEmpty(@namespace) ? name : $"{@namespace}.{name}");
        PrimaryUri = primaryUri;
        PrimaryRange = primaryRange;
        DeclarationNameRange = declarationNameRange;
        AllSourceUris = allSourceUris;
        HasParameterlessConstructor = hasParameterlessConstructor;
        TypeParamCount = typeParamCount;
        IsGeneric = typeParamCount > 0;
        Parameters = parameters;
        ReadOnlyProperties = readOnlyProperties;
        CodeBehindMembers = codeBehindMembers;
        StaticSlots = staticSlots;
        HasDefaultSlot = hasDefaultSlot;
        HasDynamicSlots = hasDynamicSlots;
        WowDocument = wowDocument;
        PartialCSharpTypes = partialCSharpTypes;
        SvgDocument = svgDocument;
    }
}

internal sealed record ComponentResolutionResult(
    ComponentResolutionStatus Status,
    ComponentContract? Contract = null,
    IReadOnlyList<ComponentContract>? AmbiguousCandidates = null,
    string? FailedImportPath = null);

internal sealed class IndexedWowDocument
{
    public string Uri { get; }
    public string FilePath { get; }
    public string NormalizedPath { get; }
    public string SourceText { get; }
    public bool IsOpenBuffer { get; }
    public string ComponentName { get; }
    public string Namespace { get; }
    public string FullName { get; }
    public string StyleTokenType { get; }
    public string StyleLang { get; }
    public LspRange ComponentRange { get; }
    public LspRange DeclarationNameRange { get; }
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
        string normalizedPath,
        string sourceText,
        bool isOpenBuffer,
        WowUiDocument ast,
        LspRange componentRange,
        LspRange declarationNameRange,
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
        NormalizedPath = normalizedPath;
        SourceText = sourceText;
        IsOpenBuffer = isOpenBuffer;
        Ast = ast;
        ComponentName = ast.ComponentName;
        Namespace = ast.Namespace;
        FullName = string.IsNullOrEmpty(ast.Namespace) ? ast.ComponentName : $"{ast.Namespace}.{ast.ComponentName}";
        StyleTokenType = string.IsNullOrWhiteSpace(ast.StyleTokenType) ? "AliasToken" : ast.StyleTokenType!.Trim();
        StyleLang = ast.StyleLang;
        ComponentRange = componentRange;
        DeclarationNameRange = declarationNameRange;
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
/// Zero-reflection bidirectional workspace and open-buffer symbol index across <c>.wowui</c>, <c>.cs</c>,
/// <c>.css</c>, and <c>.less</c> files. Implements <see cref="IWowUiExternalFileResolver"/> so unsaved buffers
/// override disk immediately without manual builds, and merges <c>.wowui</c> declarations, partial <c>.wowui.cs</c>
/// code-behind, pure C# <c>WowComponent</c>/<c>DeclarativeComponent</c> classes, and inherited members into
/// unified <see cref="ComponentContract"/> records.
/// </summary>
internal sealed class WorkspaceSymbolIndex : IWowUiExternalFileResolver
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

    internal static readonly HashSet<string> FrameworkInternalProperties = new(StringComparer.Ordinal)
    {
        "DefaultSlot", "RootNode", "MountedChildren", "StyleKey",
        "IsStyleScoped", "ActiveStyleSheet", "UnmountToken", "ComponentStyleKey"
    };

    private static readonly HashSet<string> KnownComponentBaseTypes = new(StringComparer.Ordinal)
    {
        "WowComponent",
        "DeclarativeComponent",
        "AntComponentBase",
        "ArcComponentBase",
        "AdmComponentBase",
        "AdmWowComponentBase",
        "XComponentBase",
        "XDeclarativeComponentBase",
        "ChartCanvasBase",
        "Web3DeclarativeComponentBase",
        "LucideIconBase"
    };

    private static readonly string[] BuiltInKnownNamespaces =
    [
        "WowUI.Core",
        "WowUI.Reactive",
        "WowUI.Reactive.R3",
        "WowUI.Reactive.Rx",
        "WowUI.Mvvm",
        "WowUI.Style",
        "WowUI.Layout",
        "WowUI.Controls",
        "WowUI.AntDesign",
        "WowUI.AntDesign.Mobile",
        "WowUI.AntDesign.Charts",
        "WowUI.AntDesign.X",
        "WowUI.AntDesign.Web3",
        "WowUI.ArcDesign",
        "WowUI.Lucide.Icons",
        "System",
        "System.Collections.Generic",
        "System.Linq",
        "System.Threading",
        "System.Threading.Tasks"
    ];

    private static readonly HashSet<string> KnownNonInpcTypes = new(StringComparer.Ordinal)
    {
        "string", "String", "int", "Int32", "long", "Int64", "float", "Single", "double", "Double",
        "decimal", "Decimal", "bool", "Boolean", "byte", "Byte", "short", "Int16", "uint", "UInt32",
        "ulong", "UInt64", "char", "Char", "Guid", "DateTime", "TimeSpan", "NodeId", "ColorRgba",
        "Task", "ValueTask", "Action", "Func", "CancellationToken"
    };

    private const int MaxWorkspaceCsFiles = 4000;
    private const int MaxCsFileBytes = 512 * 1024;
    private const int MaxStyleFileBytes = 512 * 1024;
    private const int MaxWorkspaceSvgFiles = 4000;
    private const int MaxSvgFileBytes = 512 * 1024;
    private const string SvgGeneratedNamespace = "WowUI.Generated.Svg";

    private readonly List<string> _workspaceRoots = [];
    private readonly HashSet<string> _scannedAssemblyProjectDirs = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _indexedMetadataAssemblies = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IndexedWowDocument> _byKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (string OriginalPath, string Text)> _pendingWowFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IndexedCSharpFile> _csFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<IndexedCSharpType>> _csTypesByName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IndexedStyleFile> _styleFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IndexedSvgDocument> _svgByKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _openSvgBuffers = new(StringComparer.OrdinalIgnoreCase);

    private int _mutationVersion;
    private int _csMutationVersion;
    private int _knownFilesVersion;
    private int _cachedKnownFilesVersion = -1;
    private List<string>? _cachedKnownImportablePaths;
    private int _cachedPureCSharpVersion = -1;
    private Dictionary<string, ComponentContract>? _cachedPureCSharpByFullName;
    private int _cachedContractsVersion = -1;
    private List<ComponentContract>? _cachedContracts;
    private Dictionary<string, List<ComponentContract>>? _cachedContractsByFullName;
    private Dictionary<string, List<ComponentContract>>? _cachedContractsByName;
    private Dictionary<string, ComponentContract>? _cachedWowContractsByKey;

    public string? ProjectRoot => _workspaceRoots.Count > 0 ? _workspaceRoots[0] : null;
    public IReadOnlyList<string> WorkspaceRoots => _workspaceRoots;
    public IEnumerable<IndexedWowDocument> AllDocuments => _byKey.Values;
    public IEnumerable<IndexedCSharpFile> AllCSharpFiles => _csFiles.Values;
    public IEnumerable<IndexedStyleFile> AllStyleFiles => _styleFiles.Values;
    public IEnumerable<IndexedSvgDocument> AllSvgDocuments => _svgByKey.Values;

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

    // =========================================================================
    // IWowUiExternalFileResolver implementation (open buffers override disk)
    // =========================================================================

    public WowPathResolutionResult ResolvePath(string importingFilePath, string relativeImportPath)
    {
        var effectiveRoot = FindContainingWorkspaceRoot(importingFilePath);
        var knownPaths = CollectKnownImportableOriginalPaths();
        return WowUiPathResolver.ResolveAgainstKnownFiles(importingFilePath, relativeImportPath, effectiveRoot, knownPaths);
    }

    public bool TryGetFileText(string normalizedPath, out string text)
    {
        var key = NormalizeKey(normalizedPath);
        if (_byKey.TryGetValue(key, out var wowDoc))
        {
            text = wowDoc.SourceText;
            return true;
        }
        if (_pendingWowFiles.TryGetValue(key, out var pending))
        {
            text = pending.Text;
            return true;
        }
        if (_styleFiles.TryGetValue(key, out var styleFile))
        {
            text = styleFile.SourceText;
            return true;
        }
        if (_openSvgBuffers.TryGetValue(key, out var openSvgText))
        {
            text = openSvgText;
            return true;
        }
        if (_svgByKey.TryGetValue(key, out var svgDoc))
        {
            text = svgDoc.SourceText;
            return true;
        }
        if (_csFiles.TryGetValue(key, out var csFile))
        {
            text = csFile.SourceText;
            return true;
        }

        text = string.Empty;
        return false;
    }

    public bool TryGetStyleText(string normalizedPath, out string text)
    {
        var key = NormalizeKey(normalizedPath);
        if (_styleFiles.TryGetValue(key, out var styleFile))
        {
            text = styleFile.SourceText;
            return true;
        }
        text = string.Empty;
        return false;
    }

    private string? FindContainingWorkspaceRoot(string importingFilePath)
    {
        if (_workspaceRoots.Count == 0 || string.IsNullOrWhiteSpace(importingFilePath))
        {
            return null;
        }

        var normImporter = WowUiPathResolver.NormalizePath(importingFilePath);
        for (var i = 0; i < _workspaceRoots.Count; i++)
        {
            var root = _workspaceRoots[i].TrimEnd('/');
            if (normImporter.Length > root.Length &&
                normImporter.StartsWith(root, StringComparison.OrdinalIgnoreCase) &&
                normImporter[root.Length] == '/')
            {
                return _workspaceRoots[i];
            }
        }

        return null;
    }

    private List<string> CollectKnownImportableOriginalPaths()
    {
        if (_cachedKnownImportablePaths is not null &&
            _cachedKnownFilesVersion == _knownFilesVersion &&
            _pendingWowFiles.Count == 0)
        {
            return _cachedKnownImportablePaths;
        }

        var list = new List<string>(_byKey.Count + _styleFiles.Count + _svgByKey.Count + _pendingWowFiles.Count);
        foreach (var doc in _byKey.Values)
        {
            if (!string.IsNullOrWhiteSpace(doc.FilePath))
            {
                list.Add(doc.FilePath);
            }
        }
        foreach (var kv in _pendingWowFiles)
        {
            if (!_byKey.ContainsKey(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value.OriginalPath))
            {
                list.Add(kv.Value.OriginalPath);
            }
        }
        foreach (var sf in _styleFiles.Values)
        {
            if (!string.IsNullOrWhiteSpace(sf.OriginalPath))
            {
                list.Add(sf.OriginalPath);
            }
        }
        foreach (var svg in _svgByKey.Values)
        {
            if (!string.IsNullOrWhiteSpace(svg.FilePath))
            {
                list.Add(svg.FilePath);
            }
        }

        if (_pendingWowFiles.Count == 0)
        {
            _cachedKnownImportablePaths = list;
            _cachedKnownFilesVersion = _knownFilesVersion;
        }

        return list;
    }

    public IReadOnlyList<string> GetKnownImportableFiles() => CollectKnownImportableOriginalPaths();

    // =========================================================================
    // Workspace scanning & live multi-file buffer updates
    // =========================================================================

    public void ScanWorkspace(string? rootUriOrPath)
    {
        var rootPath = TryToLocalPath(rootUriOrPath);
        if (string.IsNullOrEmpty(rootPath) || !Directory.Exists(rootPath))
        {
            return;
        }

        var fullRoot = Path.GetFullPath(rootPath);
        var normRoot = WowUiPathResolver.NormalizePath(fullRoot);
        var alreadyTracked = false;
        for (var i = 0; i < _workspaceRoots.Count; i++)
        {
            if (string.Equals(_workspaceRoots[i], normRoot, StringComparison.OrdinalIgnoreCase))
            {
                alreadyTracked = true;
                break;
            }
        }
        if (!alreadyTracked)
        {
            _workspaceRoots.Add(normRoot);
        }

        var wowFiles = new List<string>();
        var csFiles = new List<string>();
        var styleFiles = new List<string>();
        var svgFiles = new List<string>();
        CollectWorkspaceFiles(fullRoot, wowFiles, csFiles, styleFiles, svgFiles);

        // Phase 1: Index .css/.less styles, .svg vector assets, and .cs files, and stage .wowui texts so path imports resolve during phase 2
        for (var i = 0; i < styleFiles.Count; i++)
        {
            var file = styleFiles[i];
            var fullPath = Path.GetFullPath(file);
            var key = NormalizeKey(fullPath);
            if (_styleFiles.TryGetValue(key, out var existing) && existing.IsOpenBuffer) continue;

            try
            {
                using var handle = File.OpenHandle(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (RandomAccess.GetLength(handle) > MaxStyleFileBytes) continue;
                var text = File.ReadAllText(fullPath);
                IndexStyleDocumentCore(new Uri(fullPath).AbsoluteUri, fullPath, text, isOpenBuffer: false);
            }
            catch (IOException)
            {
                // Ignore transiently locked files during workspace scan.
            }
        }

        var svgCount = _svgByKey.Count;
        for (var i = 0; i < svgFiles.Count && svgCount < MaxWorkspaceSvgFiles; i++)
        {
            var file = svgFiles[i];
            var fullPath = Path.GetFullPath(file);
            var key = NormalizeKey(fullPath);
            if (_openSvgBuffers.ContainsKey(key) || (_svgByKey.TryGetValue(key, out var existingSvg) && existingSvg.IsOpenBuffer)) continue;
            if (_svgByKey.ContainsKey(key)) continue;

            try
            {
                using var handle = File.OpenHandle(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (RandomAccess.GetLength(handle) > MaxSvgFileBytes) continue;
                var text = File.ReadAllText(fullPath);
                IndexSvgDocumentCore(new Uri(fullPath).AbsoluteUri, fullPath, text, isOpenBuffer: false);
                svgCount++;
            }
            catch (IOException)
            {
                // Ignore transiently locked files during workspace scan.
            }
        }

        var csCount = _csFiles.Count;
        for (var i = 0; i < csFiles.Count && csCount < MaxWorkspaceCsFiles; i++)
        {
            var file = csFiles[i];
            var fullPath = Path.GetFullPath(file);
            var key = NormalizeKey(fullPath);
            if (_csFiles.TryGetValue(key, out var existing) && existing.IsOpenBuffer) continue;
            if (_csFiles.ContainsKey(key)) continue;

            try
            {
                using var handle = File.OpenHandle(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (RandomAccess.GetLength(handle) > MaxCsFileBytes) continue;
                var text = File.ReadAllText(fullPath);
                IndexCSharpDocumentCore(new Uri(fullPath).AbsoluteUri, fullPath, text, isOpenBuffer: false);
                csCount++;
            }
            catch (IOException)
            {
                // Ignore transiently locked files during workspace scan.
            }
        }

        var stagedWow = new List<(string Uri, string FullPath, string Key, string Text)>(wowFiles.Count);
        for (var i = 0; i < wowFiles.Count; i++)
        {
            var fullPath = Path.GetFullPath(wowFiles[i]);
            var key = NormalizeKey(fullPath);
            if (_byKey.TryGetValue(key, out var existing) && existing.IsOpenBuffer) continue;
            if (_byKey.ContainsKey(key)) continue;

            try
            {
                var text = File.ReadAllText(fullPath);
                _pendingWowFiles[key] = (fullPath, text);
                stagedWow.Add((new Uri(fullPath).AbsoluteUri, fullPath, key, text));
            }
            catch (IOException)
            {
                // Ignore transiently locked files during workspace scan.
            }
        }

        // Phase 2: Parse all staged .wowui files with full external file resolution available
        for (var i = 0; i < stagedWow.Count; i++)
        {
            var item = stagedWow[i];
            var buffer = new IncrementalTextBuffer(item.Text);
            var ast = WowUiParser.Parse(item.FullPath, item.Text, this);
            _byKey[item.Key] = BuildIndexedDocument(item.Uri, item.FullPath, item.Key, item.Text, isOpenBuffer: false, buffer, ast);
        }
        _pendingWowFiles.Clear();
        _knownFilesVersion++;
        InvalidateCSharpContracts();
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="uriOrPath"/> identifies a transient IDE diff snapshot
    /// or virtual document (e.g. Visual Studio <c>vctmp*.00000000.wowui</c>, non-<c>file://</c> schemes like
    /// <c>git:</c>/<c>tfvc:</c>/<c>untitled:</c>, or OS temp files outside all scanned workspace roots) that should
    /// receive single-file editor diagnostics without polluting workspace-wide component exports (<c>WOW026</c>/<c>WOW027</c>).
    /// </summary>
    public bool IsTransientDocument(string? uriOrPath)
    {
        if (string.IsNullOrWhiteSpace(uriOrPath))
        {
            return false;
        }

        var colonIdx = uriOrPath.IndexOf(':');
        if (colonIdx > 1)
        {
            var scheme = uriOrPath.AsSpan(0, colonIdx);
            var isValidScheme = true;
            for (var i = 0; i < scheme.Length; i++)
            {
                var ch = scheme[i];
                if (!(char.IsLetterOrDigit(ch) || ch is '+' or '-' or '.'))
                {
                    isValidScheme = false;
                    break;
                }
            }
            if (isValidScheme && !scheme.Equals("file".AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        var localPath = TryToLocalPath(uriOrPath) ?? uriOrPath;
        var fileName = Path.GetFileName(localPath);
        if (!string.IsNullOrEmpty(fileName))
        {
            if (fileName.StartsWith("vctmp", StringComparison.OrdinalIgnoreCase)
                && fileName.Length > 5
                && char.IsDigit(fileName[5]))
            {
                return true;
            }

            if (fileName.Contains(".00000000.", StringComparison.Ordinal))
            {
                return true;
            }
        }

        if (_workspaceRoots.Count > 0 && Path.IsPathRooted(localPath) && FindContainingWorkspaceRoot(localPath) is null)
        {
            var normFile = WowUiPathResolver.NormalizePath(localPath);
            var normTemp = WowUiPathResolver.NormalizePath(Path.GetTempPath()).TrimEnd('/');
            if (!string.IsNullOrEmpty(normTemp)
                && normFile.StartsWith(normTemp + "/", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Ensures that when a file is opened directly (e.g. single-file open in Visual Studio without a prior
    /// <c>rootUri</c> or outside previously scanned roots), its owning solution/project workspace and
    /// referenced NuGet/bin assembly metadata are lazily indexed once.
    /// </summary>
    public void EnsureWorkspaceAndReferencesIndexedForFile(string? uriOrPath)
    {
        if (IsTransientDocument(uriOrPath)) return;
        var localPath = TryToLocalPath(uriOrPath);
        if (string.IsNullOrEmpty(localPath)) return;

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(localPath);
        }
        catch
        {
            return;
        }

        var dir = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;

        var projectDir = FindNearestProjectDirectory(dir);

        // 1. If no scanned workspace root encloses this file and an owning .csproj exists, scan the owning project directory.
        //    Loose folders without a .csproj or rootUri rely on explicit didOpen / workspace/didChangeWatchedFiles.
        if (!string.IsNullOrEmpty(projectDir) && FindContainingWorkspaceRoot(fullPath) is null)
        {
            ScanWorkspace(projectDir!);
        }

        // 2. Index PE metadata of referenced assemblies for the owning .csproj (zero-reflection, AOT-safe, ~100ms).
        if (!string.IsNullOrEmpty(projectDir) && _scannedAssemblyProjectDirs.Add(projectDir!))
        {
            var indexedAssemblies = IndexProjectReferencedAssemblies(projectDir!);
            // Also scan any <ProjectReference> whose DLL isn't built yet so unbuilt sibling projects still resolve!
            ScanUnbuiltProjectReferences(projectDir!, indexedAssemblies);
        }
    }

    /// <summary>Indexes public types from a managed PE <c>.dll</c> file into the workspace symbol table.</summary>
    public bool IndexMetadataAssembly(string dllPath)
    {
        if (string.IsNullOrWhiteSpace(dllPath) || !File.Exists(dllPath)) return false;
        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(dllPath);
        }
        catch
        {
            return false;
        }

        if (!_indexedMetadataAssemblies.Add(fullPath))
        {
            return false;
        }

        var parsed = AssemblyMetadataScanner.ReadAssemblyMetadata(fullPath);
        if (parsed is null || parsed.Types.Count == 0)
        {
            return false;
        }

        var markedTypes = new IndexedCSharpType[parsed.Types.Count];
        for (var i = 0; i < parsed.Types.Count; i++)
        {
            markedTypes[i] = parsed.Types[i] with { IsMetadata = true };
        }

        var metaFile = parsed with { Types = markedTypes, IsMetadataAssembly = true };
        var key = "meta:" + NormalizeKey(fullPath);
        _csFiles[key] = metaFile;

        for (var i = 0; i < markedTypes.Length; i++)
        {
            var t = markedTypes[i];
            if (!_csTypesByName.TryGetValue(t.Name, out var list))
            {
                list = [];
                _csTypesByName[t.Name] = list;
            }
            list.Add(t);
        }

        InvalidateCSharpContracts();
        return true;
    }

    private HashSet<string> IndexProjectReferencedAssemblies(string projectDir)
    {
        var indexedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dlls = AssemblyMetadataScanner.DiscoverReferencedAssemblies(projectDir);
        for (var i = 0; i < dlls.Count; i++)
        {
            if (IndexMetadataAssembly(dlls[i]))
            {
                indexedNames.Add(Path.GetFileNameWithoutExtension(dlls[i]));
            }
        }
        return indexedNames;
    }

    private void ScanUnbuiltProjectReferences(string projectDir, HashSet<string> indexedAssemblyNames)
    {
        try
        {
            foreach (var csproj in Directory.EnumerateFiles(projectDir, "*.csproj", SearchOption.TopDirectoryOnly))
            {
                var text = File.ReadAllText(csproj);
                var pos = 0;
                while (pos < text.Length)
                {
                    var idx = text.IndexOf("<ProjectReference", pos, StringComparison.OrdinalIgnoreCase);
                    if (idx < 0) break;
                    var endTag = text.IndexOf('>', idx);
                    if (endTag < 0) break;
                    var tagSlice = text.Substring(idx, endTag - idx + 1);
                    pos = endTag + 1;

                    var incIdx = tagSlice.IndexOf("Include=", StringComparison.OrdinalIgnoreCase);
                    if (incIdx < 0) continue;
                    var q1 = tagSlice.IndexOf('"', incIdx + 8);
                    var q2 = q1 >= 0 ? tagSlice.IndexOf('"', q1 + 1) : -1;
                    if (q1 < 0 || q2 <= q1 + 1) continue;

                    var relRef = tagSlice.Substring(q1 + 1, q2 - q1 - 1).Replace('\\', Path.DirectorySeparatorChar);
                    var refProjPath = Path.GetFullPath(Path.Combine(projectDir, relRef));
                    var refAsmName = Path.GetFileNameWithoutExtension(refProjPath);
                    if (indexedAssemblyNames.Contains(refAsmName)) continue;

                    var refDir = Path.GetDirectoryName(refProjPath);
                    if (!string.IsNullOrEmpty(refDir) && Directory.Exists(refDir) && FindContainingWorkspaceRoot(refProjPath) is null)
                    {
                        ScanWorkspace(refDir);
                    }
                }
            }
        }
        catch
        {
            // Ignore malformed or mid-edit csproj files.
        }
    }

    private static string? FindNearestProjectDirectory(string startDir)
    {
        var cur = startDir;
        var steps = 0;
        while (!string.IsNullOrEmpty(cur) && steps < 8)
        {
            try
            {
                if (Directory.EnumerateFiles(cur, "*.csproj", SearchOption.TopDirectoryOnly).Any())
                {
                    return cur;
                }
            }
            catch
            {
                return null;
            }
            cur = Path.GetDirectoryName(cur);
            steps++;
        }
        return null;
    }

    public IndexedWowDocument IndexDocument(string uri, IncrementalTextBuffer buffer, WowUiDocument ast, bool isOpenBuffer = true)
        => IndexDocument(uri, buffer, ast, isOpenBuffer, out _);

    public IndexedWowDocument IndexDocument(
        string uri,
        IncrementalTextBuffer buffer,
        WowUiDocument ast,
        bool isOpenBuffer,
        out bool publicSurfaceChanged)
    {
        var filePath = TryToLocalPath(uri) ?? uri;
        var key = NormalizeKey(filePath);
        var indexed = BuildIndexedDocument(uri, filePath, key, buffer.Text, isOpenBuffer, buffer, ast);
        if (IsTransientDocument(uri))
        {
            publicSurfaceChanged = false;
            return indexed;
        }

        var hadPrev = _byKey.TryGetValue(key, out var prev);
        _byKey[key] = indexed;
        if (!hadPrev)
        {
            _knownFilesVersion++;
        }

        if (hadPrev && prev is not null && HasSamePublicContract(prev, indexed))
        {
            publicSurfaceChanged = false;
            if (_cachedContracts is not null &&
                _cachedContractsVersion == _mutationVersion &&
                _cachedWowContractsByKey is not null &&
                _cachedWowContractsByKey.TryGetValue(key, out var existingContract))
            {
                existingContract.UpdateWowDocument(indexed);
            }
            return indexed;
        }

        publicSurfaceChanged = true;
        if (hadPrev &&
            prev is not null &&
            !string.IsNullOrWhiteSpace(prev.ComponentName) &&
            !string.IsNullOrWhiteSpace(indexed.ComponentName) &&
            string.Equals(prev.FullName, indexed.FullName, StringComparison.Ordinal) &&
            _cachedContracts is not null &&
            _cachedContractsVersion == _mutationVersion &&
            _cachedWowContractsByKey is not null &&
            _cachedWowContractsByKey.TryGetValue(key, out var oldContract))
        {
            var partials = GetPartialCSharpFragments(indexed.Namespace, indexed.ComponentName);
            var updatedContract = BuildContractFromWowDocument(indexed, partials);
            ReplaceCachedWowContractInPlace(key, oldContract, updatedContract);
            return indexed;
        }

        InvalidateContracts();
        return indexed;
    }

    public void RemoveDocument(string uri)
    {
        var filePath = TryToLocalPath(uri) ?? uri;
        var key = NormalizeKey(filePath);
        if (IsTransientDocument(uri))
        {
            if (_byKey.Remove(key))
            {
                _knownFilesVersion++;
                InvalidateContracts();
            }
            return;
        }

        if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
        {
            try
            {
                var fullPath = Path.GetFullPath(filePath);
                var diskText = File.ReadAllText(fullPath);
                var buf = new IncrementalTextBuffer(diskText);
                var ast = WowUiParser.Parse(fullPath, diskText, this);
                _byKey[key] = BuildIndexedDocument(uri, fullPath, key, diskText, isOpenBuffer: false, buf, ast);
                InvalidateContracts();
                return;
            }
            catch (IOException)
            {
                // Fall through to remove stale entry.
            }
        }

        if (_byKey.Remove(key))
        {
            _knownFilesVersion++;
            InvalidateContracts();
        }
    }

    public IndexedCSharpFile IndexCSharpDocument(string uri, string text, bool isOpenBuffer = true)
    {
        var filePath = TryToLocalPath(uri) ?? uri;
        var entry = IndexCSharpDocumentCore(uri, filePath, text ?? string.Empty, isOpenBuffer);
        InvalidateCSharpContracts();
        return entry;
    }

    public void RemoveCSharpDocument(string uri)
    {
        var filePath = TryToLocalPath(uri) ?? uri;
        var key = NormalizeKey(filePath);
        if (IsTransientDocument(uri))
        {
            RemoveCSharpFileByKey(key);
            InvalidateCSharpContracts();
            return;
        }

        if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
        {
            try
            {
                var fullPath = Path.GetFullPath(filePath);
                var diskText = File.ReadAllText(fullPath);
                IndexCSharpDocumentCore(uri, fullPath, diskText, isOpenBuffer: false);
                InvalidateCSharpContracts();
                return;
            }
            catch (IOException)
            {
                // Fall through to remove stale entry.
            }
        }

        RemoveCSharpFileByKey(key);
        InvalidateCSharpContracts();
    }

    public IndexedStyleFile IndexStyleDocument(string uri, string text, bool isOpenBuffer = true)
    {
        var filePath = TryToLocalPath(uri) ?? uri;
        var key = NormalizeKey(filePath);
        var isNew = !_styleFiles.ContainsKey(key);
        var entry = IndexStyleDocumentCore(uri, filePath, text ?? string.Empty, isOpenBuffer);
        if (isNew) _knownFilesVersion++;
        return entry;
    }

    public void RemoveStyleDocument(string uri)
    {
        var filePath = TryToLocalPath(uri) ?? uri;
        var key = NormalizeKey(filePath);
        if (IsTransientDocument(uri))
        {
            if (_styleFiles.Remove(key))
            {
                _knownFilesVersion++;
            }
            return;
        }

        if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
        {
            try
            {
                var fullPath = Path.GetFullPath(filePath);
                var diskText = File.ReadAllText(fullPath);
                IndexStyleDocumentCore(uri, fullPath, diskText, isOpenBuffer: false);
                return;
            }
            catch (IOException)
            {
                // Fall through to remove stale entry.
            }
        }

        if (_styleFiles.Remove(key))
        {
            _knownFilesVersion++;
        }
    }

    public IndexedSvgDocument IndexSvgDocument(string uri, string text, bool isOpenBuffer = true)
    {
        var filePath = TryToLocalPath(uri) ?? uri;
        var entry = IndexSvgDocumentCore(uri, filePath, text ?? string.Empty, isOpenBuffer);
        InvalidateContracts();
        return entry;
    }

    public void RemoveSvgDocument(string uri)
    {
        var filePath = TryToLocalPath(uri) ?? uri;
        var key = NormalizeKey(filePath);
        _openSvgBuffers.Remove(key);
        if (IsTransientDocument(uri))
        {
            if (_svgByKey.Remove(key))
            {
                InvalidateContracts();
            }
            return;
        }

        if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
        {
            try
            {
                var fullPath = Path.GetFullPath(filePath);
                using var handle = File.OpenHandle(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (RandomAccess.GetLength(handle) <= MaxSvgFileBytes)
                {
                    var diskText = File.ReadAllText(fullPath);
                    IndexSvgDocumentCore(uri, fullPath, diskText, isOpenBuffer: false);
                    InvalidateContracts();
                    return;
                }
            }
            catch (IOException)
            {
                // Fall through to remove stale entry.
            }
        }

        if (_svgByKey.Remove(key))
        {
            InvalidateContracts();
        }
    }

    private static bool IsUnderSkippedDirectory(string filePath)
    {
        if (string.IsNullOrEmpty(filePath)) return false;
        var span = filePath.AsSpan();
        var start = 0;
        for (var i = 0; i <= span.Length; i++)
        {
            if (i == span.Length || span[i] == '/' || span[i] == '\\')
            {
                var segLen = i - start;
                if (segLen > 0)
                {
                    var seg = filePath.Substring(start, segLen);
                    if (SkippedDirectories.Contains(seg))
                    {
                        return true;
                    }
                }
                start = i + 1;
            }
        }
        return false;
    }

    public bool RefreshWatchedFileFromDisk(string uri, int changeType)
    {
        var filePath = TryToLocalPath(uri);
        if (string.IsNullOrEmpty(filePath) || IsUnderSkippedDirectory(filePath)) return false;
        var key = NormalizeKey(filePath);

        if (IsWowUiPath(filePath))
        {
            if (_byKey.TryGetValue(key, out var openDoc) && openDoc.IsOpenBuffer)
            {
                return false; // Open unsaved buffer overrides disk.
            }

            if (changeType == 3 || !File.Exists(filePath))
            {
                if (_byKey.Remove(key))
                {
                    _knownFilesVersion++;
                    InvalidateContracts();
                    return true;
                }
                return false;
            }

            try
            {
                var fullPath = Path.GetFullPath(filePath);
                var text = File.ReadAllText(fullPath);
                if (_byKey.TryGetValue(key, out var prevDoc) && string.Equals(prevDoc.SourceText, text, StringComparison.Ordinal))
                {
                    return false;
                }
                var buf = new IncrementalTextBuffer(text);
                var ast = WowUiParser.Parse(fullPath, text, this);
                IndexDocument(new Uri(fullPath).AbsoluteUri, buf, ast, isOpenBuffer: false, out _);
                return true;
            }
            catch (IOException) { return false; }
        }

        if (IsCSharpPath(filePath))
        {
            if (_csFiles.TryGetValue(key, out var openCs) && openCs.IsOpenBuffer)
            {
                return false;
            }

            if (changeType == 3 || !File.Exists(filePath))
            {
                if (!_csFiles.ContainsKey(key)) return false;
                RemoveCSharpFileByKey(key);
                InvalidateCSharpContracts();
                return true;
            }

            var fileName = Path.GetFileName(filePath);
            if (fileName.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) ||
                fileName.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            try
            {
                var fullPath = Path.GetFullPath(filePath);
                using var handle = File.OpenHandle(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (RandomAccess.GetLength(handle) > MaxCsFileBytes) return false;
                var text = File.ReadAllText(fullPath);
                if (_csFiles.TryGetValue(key, out var prevCs) && string.Equals(prevCs.SourceText, text, StringComparison.Ordinal))
                {
                    return false;
                }
                IndexCSharpDocumentCore(new Uri(fullPath).AbsoluteUri, fullPath, text, isOpenBuffer: false);
                InvalidateCSharpContracts();
                return true;
            }
            catch (IOException) { return false; }
        }

        if (IsStylePath(filePath))
        {
            if (_styleFiles.TryGetValue(key, out var openStyle) && openStyle.IsOpenBuffer)
            {
                return false;
            }

            if (changeType == 3 || !File.Exists(filePath))
            {
                if (_styleFiles.Remove(key))
                {
                    _knownFilesVersion++;
                    return true;
                }
                return false;
            }

            try
            {
                var fullPath = Path.GetFullPath(filePath);
                using var handle = File.OpenHandle(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (RandomAccess.GetLength(handle) > MaxStyleFileBytes) return false;
                var text = File.ReadAllText(fullPath);
                if (_styleFiles.TryGetValue(key, out var prevStyle) && string.Equals(prevStyle.SourceText, text, StringComparison.Ordinal))
                {
                    return false;
                }
                var isNew = !_styleFiles.ContainsKey(key);
                IndexStyleDocumentCore(new Uri(fullPath).AbsoluteUri, fullPath, text, isOpenBuffer: false);
                if (isNew) _knownFilesVersion++;
                return true;
            }
            catch (IOException) { return false; }
        }

        if (IsSvgPath(filePath))
        {
            if (_openSvgBuffers.ContainsKey(key) || (_svgByKey.TryGetValue(key, out var openSvg) && openSvg.IsOpenBuffer))
            {
                return false;
            }

            if (changeType == 3 || !File.Exists(filePath))
            {
                if (_svgByKey.Remove(key))
                {
                    _knownFilesVersion++;
                    return true;
                }
                return false;
            }

            try
            {
                var fullPath = Path.GetFullPath(filePath);
                using var handle = File.OpenHandle(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (RandomAccess.GetLength(handle) > MaxSvgFileBytes) return false;
                var text = File.ReadAllText(fullPath);
                if (_svgByKey.TryGetValue(key, out var prevSvg) && string.Equals(prevSvg.SourceText, text, StringComparison.Ordinal))
                {
                    return false;
                }
                var isNew = !_svgByKey.ContainsKey(key);
                IndexSvgDocumentCore(new Uri(fullPath).AbsoluteUri, fullPath, text, isOpenBuffer: false);
                if (isNew) _knownFilesVersion++;
                return true;
            }
            catch (IOException) { return false; }
        }

        return false;
    }

    public bool TryGet(string uriOrPath, out IndexedWowDocument? indexed)
        => _byKey.TryGetValue(NormalizeKey(uriOrPath), out indexed);

    public bool TryGetCSharpFile(string uriOrPath, out IndexedCSharpFile? csFile)
        => _csFiles.TryGetValue(NormalizeKey(uriOrPath), out csFile);

    public bool TryGetStyleFile(string uriOrPath, out IndexedStyleFile? styleFile)
        => _styleFiles.TryGetValue(NormalizeKey(uriOrPath), out styleFile);

    public bool TryGetSvgDocument(string uriOrPath, out IndexedSvgDocument? svgDoc)
        => _svgByKey.TryGetValue(NormalizeKey(uriOrPath), out svgDoc);

    // =========================================================================
    // C# Type & Partial Fragment Resolution
    // =========================================================================

    public IReadOnlyList<IndexedCSharpType> ResolveAllCSharpTypeParts(
        IndexedWowDocument? fromDoc,
        string rawTypeName,
        string? preferredNamespace = null)
    {
        var simple = StripTypeDecorators(rawTypeName);
        if (string.IsNullOrEmpty(simple)) return [];

        // Extract explicit namespace when rawTypeName is already namespace-qualified (e.g. "WowUI.ArcDesign.ArcComponentBase").
        string? explicitNamespace = ExtractQualifiedNamespace(rawTypeName);

        // Resolve @using Alias = Ns.Type;
        if (fromDoc is not null && explicitNamespace is null)
        {
            for (var i = 0; i < fromDoc.Ast.UsingDirectives.Count; i++)
            {
                var ud = fromDoc.Ast.UsingDirectives[i];
                if (ud.IsAlias && string.Equals(ud.Alias, simple, StringComparison.Ordinal))
                {
                    var target = ud.Target.Trim();
                    var lastDot = target.LastIndexOf('.');
                    if (lastDot > 0)
                    {
                        explicitNamespace = target.Substring(0, lastDot);
                        simple = StripTypeDecorators(target.Substring(lastDot + 1));
                    }
                    else
                    {
                        simple = StripTypeDecorators(target);
                    }
                    break;
                }
            }
        }

        // 1. Nested types in active .wowui file
        if (fromDoc is not null && explicitNamespace is null)
        {
            List<IndexedCSharpType>? nestedMatches = null;
            for (var i = 0; i < fromDoc.NestedTypes.Count; i++)
            {
                if (string.Equals(fromDoc.NestedTypes[i].Name, simple, StringComparison.Ordinal))
                {
                    nestedMatches ??= [];
                    nestedMatches.Add(fromDoc.NestedTypes[i]);
                }
            }
            if (nestedMatches is not null) return nestedMatches;
        }

        // 2. Workspace .cs files & metadata assemblies (merge all partial fragments in the chosen namespace!)
        if (_csTypesByName.TryGetValue(simple, out var candidates) && candidates.Count > 0)
        {
            if (explicitNamespace is not null)
            {
                var exact = FilterByNamespace(candidates, explicitNamespace);
                if (exact.Count > 0) return exact;
            }

            if (!string.IsNullOrWhiteSpace(preferredNamespace))
            {
                var pref = FilterByNamespace(candidates, preferredNamespace!);
                if (pref.Count > 0) return pref;
            }

            if (fromDoc is not null)
            {
                var sameNs = FilterByNamespace(candidates, fromDoc.Namespace);
                if (sameNs.Count > 0) return sameNs;

                for (var i = 0; i < fromDoc.Ast.Usings.Count; i++)
                {
                    var usingNs = FilterByNamespace(candidates, fromDoc.Ast.Usings[i]);
                    if (usingNs.Count > 0) return usingNs;
                }

                for (var i = 0; i < fromDoc.Ast.Imports.Count; i++)
                {
                    var imp = fromDoc.Ast.Imports[i];
                    if (imp.Kind == WowImportKind.NamespaceOrType && !imp.IsAlias)
                    {
                        var impNs = FilterByNamespace(candidates, imp.Target);
                        if (impNs.Count > 0) return impNs;
                    }
                }
            }

            var chosenNs = candidates[0].Namespace;
            return FilterByNamespace(candidates, chosenNs);
        }

        // 3. Nested types in other open/workspace .wowui files
        foreach (var doc in _byKey.Values)
        {
            for (var i = 0; i < doc.NestedTypes.Count; i++)
            {
                if (string.Equals(doc.NestedTypes[i].Name, simple, StringComparison.Ordinal))
                {
                    return [doc.NestedTypes[i]];
                }
            }
        }

        return [];
    }

    public IndexedCSharpType? ResolveCSharpType(IndexedWowDocument? fromDoc, string rawTypeName)
    {
        var parts = ResolveAllCSharpTypeParts(fromDoc, rawTypeName);
        return parts.Count > 0 ? parts[0] : null;
    }

    public IReadOnlyList<IndexedCSharpType> GetPartialCSharpFragments(string @namespace, string typeName)
    {
        if (!_csTypesByName.TryGetValue(typeName, out var candidates) || candidates.Count == 0)
        {
            return [];
        }

        var result = new List<IndexedCSharpType>();
        for (var i = 0; i < candidates.Count; i++)
        {
            var c = candidates[i];
            if (c.IsMetadata) continue;
            if (string.Equals(c.Namespace, @namespace, StringComparison.Ordinal))
            {
                result.Add(c);
            }
        }
        return result;
    }

    public IReadOnlyList<IndexedScriptMember> GetCodeBehindMembers(IndexedWowDocument indexed)
    {
        var partials = GetPartialCSharpFragments(indexed.Namespace, indexed.ComponentName);
        if (partials.Count == 0) return [];

        var list = new List<IndexedScriptMember>();
        for (var i = 0; i < partials.Count; i++)
        {
            var p = partials[i];
            for (var m = 0; m < p.Members.Count; m++)
            {
                list.Add(p.Members[m]);
            }
        }
        return list;
    }

    // =========================================================================
    // Unified Bidirectional Component Contract & Strict Resolution
    // =========================================================================

    public IReadOnlyList<ComponentContract> GetAllComponentContracts()
    {
        EnsureContractsBuilt();
        return _cachedContracts!;
    }

    /// <summary>Returns all indexed components (workspace + PE metadata) matching simple name <paramref name="simpleName"/> regardless of current <c>@using</c> directives.</summary>
    public IReadOnlyList<ComponentContract> FindComponentsBySimpleName(string simpleName)
    {
        if (string.IsNullOrWhiteSpace(simpleName)) return [];
        EnsureContractsBuilt();
        var clean = StripTypeDecorators(simpleName);
        if (_cachedContractsByName!.TryGetValue(clean, out var list) && list.Count > 0)
        {
            return list;
        }
        return [];
    }

    /// <summary>Returns all constructible components in workspace + PE metadata whose namespace is not yet visible in <paramref name="fromDoc"/>.</summary>
    public IReadOnlyList<ComponentContract> FindUnimportedComponentsForDocument(IndexedWowDocument fromDoc)
    {
        EnsureContractsBuilt();
        var visible = GetVisibleComponentsForDocument(fromDoc);
        var visibleFullNames = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < visible.Count; i++)
        {
            visibleFullNames.Add(visible[i].FullName);
        }

        var result = new List<ComponentContract>();
        var seenFullNames = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < _cachedContracts!.Count; i++)
        {
            var c = _cachedContracts[i];
            if (string.IsNullOrWhiteSpace(c.Namespace) || string.IsNullOrWhiteSpace(c.Name)) continue;
            if (!c.HasParameterlessConstructor) continue;
            if (visibleFullNames.Contains(c.FullName)) continue;
            if (AutoImportHelper.IsNamespaceVisible(fromDoc, c.Namespace)) continue;
            if (seenFullNames.Add(c.FullName))
            {
                result.Add(c);
            }
        }

        return result;
    }

    /// <summary>Returns all workspace + PE metadata C# types matching <paramref name="simpleName"/> regardless of current <c>@using</c> directives.</summary>
    public IReadOnlyList<IndexedCSharpType> FindTypesBySimpleName(string simpleName)
    {
        var clean = StripTypeDecorators(simpleName);
        if (string.IsNullOrEmpty(clean)) return [];
        if (!_csTypesByName.TryGetValue(clean, out var list) || list.Count == 0) return [];

        // Deduplicate by FullName, preferring source declarations over PE metadata entries
        var byFullName = new Dictionary<string, IndexedCSharpType>(StringComparer.Ordinal);
        for (var i = 0; i < list.Count; i++)
        {
            var t = list[i];
            var full = string.IsNullOrEmpty(t.Namespace) ? t.Name : $"{t.Namespace}.{t.Name}";
            if (!byFullName.TryGetValue(full, out var existing) || (existing.IsMetadata && !t.IsMetadata))
            {
                byFullName[full] = t;
            }
        }
        return [.. byFullName.Values];
    }

    /// <summary>Resolves an enum type by name (first in scope of <paramref name="fromDoc"/>, then across workspace + PE metadata).</summary>
    public IndexedCSharpType? ResolveEnumType(IndexedWowDocument? fromDoc, string rawTypeName)
    {
        var direct = ResolveCSharpType(fromDoc, rawTypeName);
        if (direct is not null && string.Equals(direct.Kind, "enum", StringComparison.Ordinal))
        {
            return direct;
        }

        var all = FindTypesBySimpleName(rawTypeName);
        for (var i = 0; i < all.Count; i++)
        {
            if (string.Equals(all[i].Kind, "enum", StringComparison.Ordinal))
            {
                return all[i];
            }
        }
        return null;
    }

    /// <summary>Returns all distinct namespaces known across workspace <c>.wowui</c>/<c>.cs</c> files, referenced PE metadata, and core WowUI/BCL namespaces.</summary>
    public IReadOnlyList<string> GetAllKnownNamespaces()
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < BuiltInKnownNamespaces.Length; i++)
        {
            set.Add(BuiltInKnownNamespaces[i]);
        }

        foreach (var doc in _byKey.Values)
        {
            if (!string.IsNullOrWhiteSpace(doc.Namespace) && !string.Equals(doc.Namespace, "WowUI.Generated", StringComparison.Ordinal))
            {
                set.Add(doc.Namespace);
            }
        }

        foreach (var cs in _csFiles.Values)
        {
            if (!string.IsNullOrWhiteSpace(cs.Namespace)) set.Add(cs.Namespace);
            for (var i = 0; i < cs.Types.Count; i++)
            {
                var ns = cs.Types[i].Namespace;
                if (!string.IsNullOrWhiteSpace(ns)) set.Add(ns);
            }
        }

        var sorted = new List<string>(set);
        sorted.Sort(StringComparer.Ordinal);
        return sorted;
    }

    public ComponentContract? GetContractForWowDocument(IndexedWowDocument doc)
    {
        EnsureContractsBuilt();
        if (_cachedContractsByFullName!.TryGetValue(doc.FullName, out var list))
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i].WowDocument is not null &&
                    string.Equals(list[i].WowDocument!.NormalizedPath, doc.NormalizedPath, StringComparison.OrdinalIgnoreCase))
                {
                    return list[i];
                }
            }
            if (list.Count > 0) return list[0];
        }
        return null;
    }

    public bool HasDuplicateComponentExport(IndexedWowDocument doc, out string? conflictingUri)
    {
        conflictingUri = null;
        if (string.IsNullOrWhiteSpace(doc.ComponentName)) return false;

        foreach (var other in _byKey.Values)
        {
            if (string.Equals(other.NormalizedPath, doc.NormalizedPath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (string.Equals(other.FullName, doc.FullName, StringComparison.Ordinal))
            {
                conflictingUri = other.Uri;
                return true;
            }
        }

        // Also check non-partial C# source classes declaring the exact same FullName
        var csParts = GetPartialCSharpFragments(doc.Namespace, doc.ComponentName);
        for (var i = 0; i < csParts.Count; i++)
        {
            if (!csParts[i].IsPartial && !csParts[i].IsMetadata)
            {
                conflictingUri = csParts[i].Uri;
                return true;
            }
        }

        return false;
    }

    public IndexedWowDocument? ResolveComponent(IndexedWowDocument fromDoc, string tagName)
    {
        var res = ResolveComponentContract(fromDoc, tagName);
        return res.Status == ComponentResolutionStatus.Resolved ? res.Contract?.WowDocument : null;
    }

    public ComponentResolutionResult ResolveComponentContract(IndexedWowDocument fromDoc, string tagName)
    {
        if (string.IsNullOrWhiteSpace(tagName))
        {
            return new ComponentResolutionResult(ComponentResolutionStatus.NotFound);
        }

        EnsureContractsBuilt();

        // 1. Quoted path @import in fromDoc (exact alias or exported component name; NEVER fall back on path failure!)
        List<ComponentContract>? pathMatches = null;
        string? failedPathImport = null;

        for (var i = 0; i < fromDoc.Ast.Imports.Count; i++)
        {
            var imp = fromDoc.Ast.Imports[i];
            if (imp.Kind != WowImportKind.ComponentFile && imp.Kind != WowImportKind.SvgFile) continue;

            if (imp.Kind == WowImportKind.SvgFile)
            {
                if (imp.IsAlias && string.Equals(imp.Alias, tagName, StringComparison.Ordinal))
                {
                    var res = ResolvePath(fromDoc.FilePath, imp.Target);
                    if (!res.IsSuccess)
                    {
                        return new ComponentResolutionResult(ComponentResolutionStatus.PathImportFailed, FailedImportPath: imp.Target);
                    }

                    if (_svgByKey.TryGetValue(NormalizeKey(res.NormalizedPath), out var svgDoc))
                    {
                        return new ComponentResolutionResult(
                            ComponentResolutionStatus.Resolved,
                            BuildSvgComponentContract(svgDoc, imp.Alias!));
                    }

                    return new ComponentResolutionResult(ComponentResolutionStatus.PathImportFailed, FailedImportPath: imp.Target);
                }

                if (!imp.IsAlias)
                {
                    var derived = SvgAssetParser.DeriveComponentNameFromFilePath(imp.Target);
                    var res = ResolvePath(fromDoc.FilePath, imp.Target);
                    if (res.IsSuccess)
                    {
                        if (_svgByKey.TryGetValue(NormalizeKey(res.NormalizedPath), out var svgDoc) &&
                            string.Equals(svgDoc.DerivedExportName, tagName, StringComparison.Ordinal))
                        {
                            pathMatches ??= [];
                            AddUniqueContract(pathMatches, BuildSvgComponentContract(svgDoc, svgDoc.DerivedExportName));
                        }
                    }
                    else if (string.Equals(derived, tagName, StringComparison.OrdinalIgnoreCase))
                    {
                        failedPathImport ??= imp.Target;
                    }
                }

                continue;
            }

            if (imp.IsAlias && string.Equals(imp.Alias, tagName, StringComparison.Ordinal))
            {
                var res = ResolvePath(fromDoc.FilePath, imp.Target);
                if (!res.IsSuccess)
                {
                    return new ComponentResolutionResult(ComponentResolutionStatus.PathImportFailed, FailedImportPath: imp.Target);
                }

                if (_byKey.TryGetValue(NormalizeKey(res.NormalizedPath), out var targetDoc))
                {
                    var contract = GetContractForWowDocument(targetDoc);
                    if (contract is not null)
                    {
                        return new ComponentResolutionResult(ComponentResolutionStatus.Resolved, contract);
                    }
                }

                return new ComponentResolutionResult(ComponentResolutionStatus.PathImportFailed, FailedImportPath: imp.Target);
            }

            if (!imp.IsAlias)
            {
                var res = ResolvePath(fromDoc.FilePath, imp.Target);
                if (res.IsSuccess)
                {
                    if (_byKey.TryGetValue(NormalizeKey(res.NormalizedPath), out var targetDoc) &&
                        string.Equals(targetDoc.ComponentName, tagName, StringComparison.Ordinal))
                    {
                        var contract = GetContractForWowDocument(targetDoc);
                        if (contract is not null)
                        {
                            pathMatches ??= [];
                            AddUniqueContract(pathMatches, contract);
                        }
                    }
                }
                else
                {
                    var stem = Path.GetFileNameWithoutExtension(imp.Target.Replace('\\', '/'));
                    if (string.Equals(stem, tagName, StringComparison.OrdinalIgnoreCase))
                    {
                        failedPathImport ??= imp.Target;
                    }
                }
            }
        }

        if (pathMatches is not null && pathMatches.Count > 0)
        {
            return pathMatches.Count == 1
                ? new ComponentResolutionResult(ComponentResolutionStatus.Resolved, pathMatches[0])
                : new ComponentResolutionResult(ComponentResolutionStatus.Ambiguous, AmbiguousCandidates: pathMatches);
        }

        if (failedPathImport is not null)
        {
            return new ComponentResolutionResult(ComponentResolutionStatus.PathImportFailed, FailedImportPath: failedPathImport);
        }

        // 2. Legacy unquoted @import Alias = Target
        for (var i = 0; i < fromDoc.Ast.Imports.Count; i++)
        {
            var imp = fromDoc.Ast.Imports[i];
            if (imp.Kind == WowImportKind.NamespaceOrType &&
                imp.IsAlias &&
                string.Equals(imp.Alias, tagName, StringComparison.Ordinal))
            {
                var byFull = FindContractsByFullName(imp.Target);
                if (byFull.Count == 1) return new ComponentResolutionResult(ComponentResolutionStatus.Resolved, byFull[0]);
                if (byFull.Count > 1) return new ComponentResolutionResult(ComponentResolutionStatus.Ambiguous, AmbiguousCandidates: byFull);

                if (fromDoc.Ast.SyntaxKind == WowComponentSyntaxKind.LegacyThreeSection)
                {
                    var simpleTarget = StripTypeDecorators(imp.Target);
                    var legacyMatch = FindSingleLegacyWowContract(simpleTarget);
                    if (legacyMatch is not null)
                    {
                        return new ComponentResolutionResult(ComponentResolutionStatus.Resolved, legacyMatch);
                    }
                }

                return new ComponentResolutionResult(ComponentResolutionStatus.NotFound);
            }
        }

        // 3. C# type alias @using UiCard = Market.Components.WowCard;
        for (var i = 0; i < fromDoc.Ast.UsingDirectives.Count; i++)
        {
            var ud = fromDoc.Ast.UsingDirectives[i];
            if (ud.IsAlias && string.Equals(ud.Alias, tagName, StringComparison.Ordinal))
            {
                var byFull = FindContractsByFullName(ud.Target);
                if (byFull.Count == 1) return new ComponentResolutionResult(ComponentResolutionStatus.Resolved, byFull[0]);
                if (byFull.Count > 1) return new ComponentResolutionResult(ComponentResolutionStatus.Ambiguous, AmbiguousCandidates: byFull);
                return new ComponentResolutionResult(ComponentResolutionStatus.NotFound);
            }
        }

        // 4. Exact FullName match (e.g. WowUI.Demo.Shared.WowButton)
        var exactMatches = FindContractsByFullName(tagName);
        if (exactMatches.Count == 1) return new ComponentResolutionResult(ComponentResolutionStatus.Resolved, exactMatches[0]);
        if (exactMatches.Count > 1) return new ComponentResolutionResult(ComponentResolutionStatus.Ambiguous, AmbiguousCandidates: exactMatches);

        if (!tagName.Contains('.', StringComparison.Ordinal))
        {
            // 5. Same namespace as fromDoc (both .wowui and pure C# components)
            if (!string.IsNullOrEmpty(fromDoc.Namespace))
            {
                var sameNsMatches = FindContractsByFullName(fromDoc.Namespace + "." + tagName);
                if (sameNsMatches.Count == 1) return new ComponentResolutionResult(ComponentResolutionStatus.Resolved, sameNsMatches[0]);
                if (sameNsMatches.Count > 1) return new ComponentResolutionResult(ComponentResolutionStatus.Ambiguous, AmbiguousCandidates: sameNsMatches);
            }

            // 6. Visible namespaces from @using and legacy non-alias @import
            var visibleNamespaces = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < fromDoc.Ast.UsingDirectives.Count; i++)
            {
                var ud = fromDoc.Ast.UsingDirectives[i];
                if (!ud.IsAlias && !ud.IsStatic && !string.IsNullOrWhiteSpace(ud.Target))
                {
                    visibleNamespaces.Add(ud.Target.Trim());
                }
            }
            for (var i = 0; i < fromDoc.Ast.Usings.Count; i++)
            {
                var u = fromDoc.Ast.Usings[i].Trim();
                if (!u.Contains('=', StringComparison.Ordinal) && !u.StartsWith("static ", StringComparison.Ordinal))
                {
                    visibleNamespaces.Add(u);
                }
            }
            for (var i = 0; i < fromDoc.Ast.Imports.Count; i++)
            {
                var imp = fromDoc.Ast.Imports[i];
                if (imp.Kind == WowImportKind.NamespaceOrType && !imp.IsAlias && !string.IsNullOrWhiteSpace(imp.Target))
                {
                    visibleNamespaces.Add(imp.Target.Trim());
                }
            }

            List<ComponentContract>? nsMatches = null;
            foreach (var ns in visibleNamespaces)
            {
                var found = FindContractsByFullName(ns + "." + tagName);
                for (var k = 0; k < found.Count; k++)
                {
                    nsMatches ??= [];
                    AddUniqueContract(nsMatches, found[k]);
                }
            }

            if (nsMatches is not null && nsMatches.Count > 0)
            {
                return nsMatches.Count == 1
                    ? new ComponentResolutionResult(ComponentResolutionStatus.Resolved, nsMatches[0])
                    : new ComponentResolutionResult(ComponentResolutionStatus.Ambiguous, AmbiguousCandidates: nsMatches);
            }
        }

        // 7. Legacy-only fallback (NEVER used for C+D ComponentDeclaration files!)
        if (fromDoc.Ast.SyntaxKind == WowComponentSyntaxKind.LegacyThreeSection)
        {
            var simpleName = StripTypeDecorators(tagName);
            var legacyMatch = FindSingleLegacyWowContract(simpleName);
            if (legacyMatch is not null)
            {
                return new ComponentResolutionResult(ComponentResolutionStatus.Resolved, legacyMatch);
            }
        }

        return new ComponentResolutionResult(ComponentResolutionStatus.NotFound);
    }

    public ComponentContract? ResolveComponentFromCSharpFile(IndexedCSharpFile csFile, string typeName)
    {
        if (string.IsNullOrWhiteSpace(typeName)) return null;
        EnsureContractsBuilt();

        var cleaned = StripTypeDecorators(typeName);
        if (csFile.UsingAliases.TryGetValue(cleaned, out var aliasedTarget))
        {
            var aliased = FindContractsByFullName(aliasedTarget);
            if (aliased.Count == 1) return aliased[0];
        }

        if (typeName.Contains('.', StringComparison.Ordinal))
        {
            var full = FindContractsByFullName(typeName.Trim());
            if (full.Count == 1) return full[0];
        }

        if (!string.IsNullOrEmpty(csFile.Namespace))
        {
            var sameNs = FindContractsByFullName(csFile.Namespace + "." + cleaned);
            if (sameNs.Count == 1) return sameNs[0];
        }

        List<ComponentContract>? visible = null;
        for (var i = 0; i < csFile.Usings.Count; i++)
        {
            var found = FindContractsByFullName(csFile.Usings[i] + "." + cleaned);
            for (var k = 0; k < found.Count; k++)
            {
                visible ??= [];
                AddUniqueContract(visible, found[k]);
            }
        }
        if (visible is not null && visible.Count == 1) return visible[0];

        // If namespace wasn't specified in a small snippet file, allow unambiguous simple name match
        if (string.IsNullOrEmpty(csFile.Namespace) &&
            _cachedContractsByName!.TryGetValue(cleaned, out var byName) &&
            byName.Count == 1)
        {
            return byName[0];
        }

        return null;
    }

    public IReadOnlyList<ComponentContract> GetVisibleComponentsForDocument(IndexedWowDocument fromDoc)
    {
        EnsureContractsBuilt();
        var visibleNamespaces = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(fromDoc.Namespace))
        {
            visibleNamespaces.Add(fromDoc.Namespace);
        }
        for (var i = 0; i < fromDoc.Ast.UsingDirectives.Count; i++)
        {
            var ud = fromDoc.Ast.UsingDirectives[i];
            if (!ud.IsAlias && !ud.IsStatic && !string.IsNullOrWhiteSpace(ud.Target))
            {
                visibleNamespaces.Add(ud.Target.Trim());
            }
        }
        for (var i = 0; i < fromDoc.Ast.Usings.Count; i++)
        {
            var u = fromDoc.Ast.Usings[i].Trim();
            if (!u.Contains('=', StringComparison.Ordinal)) visibleNamespaces.Add(u);
        }
        for (var i = 0; i < fromDoc.Ast.Imports.Count; i++)
        {
            var imp = fromDoc.Ast.Imports[i];
            if (imp.Kind == WowImportKind.NamespaceOrType && !imp.IsAlias)
            {
                visibleNamespaces.Add(imp.Target.Trim());
            }
        }

        var result = new List<ComponentContract>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Path-imported components and SVG vector assets
        for (var i = 0; i < fromDoc.Ast.Imports.Count; i++)
        {
            var imp = fromDoc.Ast.Imports[i];
            if (imp.Kind == WowImportKind.ComponentFile)
            {
                var res = ResolvePath(fromDoc.FilePath, imp.Target);
                if (res.IsSuccess && _byKey.TryGetValue(NormalizeKey(res.NormalizedPath), out var targetDoc))
                {
                    var c = GetContractForWowDocument(targetDoc);
                    if (c is not null && seen.Add(c.PrimaryUri))
                    {
                        result.Add(c);
                    }
                }
            }
            else if (imp.Kind == WowImportKind.SvgFile)
            {
                var res = ResolvePath(fromDoc.FilePath, imp.Target);
                if (res.IsSuccess && _svgByKey.TryGetValue(NormalizeKey(res.NormalizedPath), out var svgDoc))
                {
                    var exposedName = imp.IsAlias && !string.IsNullOrEmpty(imp.Alias)
                        ? imp.Alias!
                        : svgDoc.DerivedExportName;
                    if (seen.Add(svgDoc.Uri + "|" + exposedName))
                    {
                        result.Add(BuildSvgComponentContract(svgDoc, exposedName));
                    }
                }
            }
        }

        // Same namespace + @using visible components (both .wowui and pure C#!)
        for (var i = 0; i < _cachedContracts!.Count; i++)
        {
            var c = _cachedContracts[i];
            if (fromDoc.Ast.SyntaxKind == WowComponentSyntaxKind.LegacyThreeSection)
            {
                // Preserve legacy workspace visibility for .wowui + visible pure C# components
                if (c.WowDocument is not null || visibleNamespaces.Contains(c.Namespace))
                {
                    if (seen.Add(c.PrimaryUri)) result.Add(c);
                }
            }
            else if (visibleNamespaces.Contains(c.Namespace))
            {
                if (seen.Add(c.PrimaryUri)) result.Add(c);
            }
        }

        return result;
    }

    public IReadOnlyList<ComponentContract> GetVisibleComponentsForCSharpFile(IndexedCSharpFile csFile)
    {
        EnsureContractsBuilt();
        var visibleNs = new HashSet<string>(csFile.Usings, StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(csFile.Namespace))
        {
            visibleNs.Add(csFile.Namespace);
        }

        var result = new List<ComponentContract>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < _cachedContracts!.Count; i++)
        {
            var c = _cachedContracts[i];
            if (c.WowDocument is null) continue;
            if (string.IsNullOrEmpty(csFile.Namespace) || visibleNs.Contains(c.Namespace))
            {
                if (seen.Add(c.FullName)) result.Add(c);
            }
        }
        return result;
    }

    public IReadOnlyList<IndexedWowDocument> GetImportingComponentsForStyle(string styleUriOrPath)
    {
        var styleKey = NormalizeKey(styleUriOrPath);
        var result = new List<IndexedWowDocument>();

        foreach (var doc in _byKey.Values)
        {
            for (var i = 0; i < doc.Ast.Imports.Count; i++)
            {
                var imp = doc.Ast.Imports[i];
                if (imp.Kind != WowImportKind.StyleFile) continue;
                var res = ResolvePath(doc.FilePath, imp.Target);
                if (res.IsSuccess && string.Equals(NormalizeKey(res.NormalizedPath), styleKey, StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(doc);
                    break;
                }
            }
        }

        return result;
    }

    public WowUiEmitOptions BuildEmitOptions(IndexedWowDocument indexed)
    {
        var resolvedTypes = new Dictionary<string, string>(StringComparer.Ordinal);
        var resolvedNames = new Dictionary<string, string>(StringComparer.Ordinal);

        for (var i = 0; i < indexed.Ast.Imports.Count; i++)
        {
            var imp = indexed.Ast.Imports[i];
            if (imp.Kind == WowImportKind.ComponentFile)
            {
                var res = ResolvePath(indexed.FilePath, imp.Target);
                if (res.IsSuccess && _byKey.TryGetValue(NormalizeKey(res.NormalizedPath), out var targetDoc))
                {
                    resolvedTypes[imp.Target] = targetDoc.FullName;
                    resolvedNames[imp.Target] = targetDoc.ComponentName;
                }
            }
            else if (imp.Kind == WowImportKind.SvgFile)
            {
                var res = ResolvePath(indexed.FilePath, imp.Target);
                if (res.IsSuccess && _svgByKey.TryGetValue(NormalizeKey(res.NormalizedPath), out var svgDoc))
                {
                    resolvedTypes[imp.Target] = svgDoc.GeneratedFullTypeName;
                    resolvedNames[imp.Target] = svgDoc.DerivedExportName;
                }
            }
        }

        var externalSignals = new HashSet<string>(StringComparer.Ordinal);
        var externalRoots = new HashSet<string>(StringComparer.Ordinal);
        var partials = GetPartialCSharpFragments(indexed.Namespace, indexed.ComponentName);

        for (var i = 0; i < partials.Count; i++)
        {
            var p = partials[i];
            for (var m = 0; m < p.Members.Count; m++)
            {
                var mem = p.Members[m];
                if (mem.Kind != ScriptMemberKind.Field && mem.Kind != ScriptMemberKind.Property) continue;
                if (mem.IsStatic) continue;

                var simpleType = StripTypeDecorators(mem.TypeName);
                if (string.Equals(simpleType, "Signal", StringComparison.Ordinal))
                {
                    externalSignals.Add(mem.Name);
                }
                else if (!string.Equals(simpleType, "IReadOnlySignal", StringComparison.Ordinal) &&
                         !string.Equals(simpleType, "Computed", StringComparison.Ordinal) &&
                         !KnownNonInpcTypes.Contains(simpleType))
                {
                    externalRoots.Add(mem.Name);
                }
            }
        }

        return new WowUiEmitOptions
        {
            ResolvedPathImportTypes = resolvedTypes.Count > 0 ? resolvedTypes : null,
            ResolvedPathImportExportNames = resolvedNames.Count > 0 ? resolvedNames : null,
            ExternalDeclaredSignals = externalSignals.Count > 0 ? externalSignals : null,
            ExternalValueRoots = externalRoots.Count > 0 ? externalRoots : null
        };
    }

    public bool IsKnownNonComponentCSharpType(IndexedWowDocument fromDoc, string tagName)
    {
        var parts = ResolveAllCSharpTypeParts(fromDoc, tagName);
        if (parts.Count == 0) return false;
        // If it derives from WowComponent/DeclarativeComponent/AntComponentBase, it IS a component
        return !IsDerivedFromComponent(parts[0].Namespace, parts[0].Name);
    }

    // =========================================================================
    // Contract construction (cached per _mutationVersion)
    // =========================================================================

    private void InvalidateContracts()
    {
        _mutationVersion++;
    }

    private void InvalidateCSharpContracts()
    {
        _csMutationVersion++;
        _mutationVersion++;
    }

    private static bool HasSamePublicContract(IndexedWowDocument prev, IndexedWowDocument next)
    {
        if (!string.Equals(prev.Namespace, next.Namespace, StringComparison.Ordinal) ||
            !string.Equals(prev.ComponentName, next.ComponentName, StringComparison.Ordinal) ||
            !string.Equals(prev.Ast.BaseType, next.Ast.BaseType, StringComparison.Ordinal) ||
            !string.Equals(prev.StyleTokenType, next.StyleTokenType, StringComparison.Ordinal) ||
            prev.ComponentRange != next.ComponentRange ||
            prev.DeclarationNameRange != next.DeclarationNameRange)
        {
            return false;
        }

        var prevTp = prev.Ast.TypeParams;
        var nextTp = next.Ast.TypeParams;
        if (prevTp.Count != nextTp.Count) return false;
        for (var i = 0; i < prevTp.Count; i++)
        {
            if (!string.Equals(prevTp[i].Name, nextTp[i].Name, StringComparison.Ordinal)) return false;
        }

        if (prev.Params.Count != next.Params.Count) return false;
        for (var i = 0; i < prev.Params.Count; i++)
        {
            var a = prev.Params[i];
            var b = next.Params[i];
            if (!string.Equals(a.Name, b.Name, StringComparison.Ordinal) ||
                !string.Equals(a.TypeName, b.TypeName, StringComparison.Ordinal) ||
                !string.Equals(a.DefaultExpression, b.DefaultExpression, StringComparison.Ordinal) ||
                a.NameRange != b.NameRange)
            {
                return false;
            }
        }

        if (prev.Slots.Count != next.Slots.Count) return false;
        for (var i = 0; i < prev.Slots.Count; i++)
        {
            if (!string.Equals(prev.Slots[i].Name, next.Slots[i].Name, StringComparison.Ordinal))
            {
                return false;
            }
        }

        // Compare public non-static script members (the only ones exposed in ComponentContract)
        var prevPubCount = 0;
        for (var i = 0; i < prev.ScriptMembers.Count; i++)
        {
            if (prev.ScriptMembers[i].IsPublic && !prev.ScriptMembers[i].IsStatic) prevPubCount++;
        }
        var nextPubCount = 0;
        for (var i = 0; i < next.ScriptMembers.Count; i++)
        {
            if (next.ScriptMembers[i].IsPublic && !next.ScriptMembers[i].IsStatic) nextPubCount++;
        }
        if (prevPubCount != nextPubCount) return false;

        var pi = 0;
        var ni = 0;
        while (pi < prev.ScriptMembers.Count && ni < next.ScriptMembers.Count)
        {
            while (pi < prev.ScriptMembers.Count && !(prev.ScriptMembers[pi].IsPublic && !prev.ScriptMembers[pi].IsStatic)) pi++;
            while (ni < next.ScriptMembers.Count && !(next.ScriptMembers[ni].IsPublic && !next.ScriptMembers[ni].IsStatic)) ni++;
            if (pi >= prev.ScriptMembers.Count || ni >= next.ScriptMembers.Count) break;
            var a = prev.ScriptMembers[pi++];
            var b = next.ScriptMembers[ni++];
            if (a.Kind != b.Kind ||
                a.IsWritable != b.IsWritable ||
                a.IsReadOnlyProperty != b.IsReadOnlyProperty ||
                !string.Equals(a.Name, b.Name, StringComparison.Ordinal) ||
                !string.Equals(a.TypeName, b.TypeName, StringComparison.Ordinal) ||
                !string.Equals(a.Signature, b.Signature, StringComparison.Ordinal) ||
                !string.Equals(a.DefaultExpression, b.DefaultExpression, StringComparison.Ordinal) ||
                a.NameRange != b.NameRange)
            {
                return false;
            }
        }

        return true;
    }

    private void ReplaceCachedWowContractInPlace(string key, ComponentContract oldContract, ComponentContract updatedContract)
    {
        _cachedWowContractsByKey![key] = updatedContract;

        var idx = _cachedContracts!.IndexOf(oldContract);
        if (idx >= 0) _cachedContracts[idx] = updatedContract;

        if (_cachedContractsByFullName!.TryGetValue(oldContract.FullName, out var fullList))
        {
            var fi = fullList.IndexOf(oldContract);
            if (fi >= 0) fullList[fi] = updatedContract;
        }

        if (_cachedContractsByName!.TryGetValue(oldContract.Name, out var nameList))
        {
            var ni = nameList.IndexOf(oldContract);
            if (ni >= 0) nameList[ni] = updatedContract;
        }
    }

    private void EnsurePureCSharpContractsBuilt()
    {
        if (_cachedPureCSharpByFullName is not null && _cachedPureCSharpVersion == _csMutationVersion)
        {
            return;
        }

        var csGroups = new Dictionary<string, List<IndexedCSharpType>>(StringComparer.Ordinal);
        var sourceFullNames = new HashSet<string>(StringComparer.Ordinal);

        foreach (var csFile in _csFiles.Values)
        {
            if (csFile.IsMetadataAssembly) continue;
            for (var i = 0; i < csFile.Types.Count; i++)
            {
                var t = csFile.Types[i];
                if (t.Kind != "class" && t.Kind != "record") continue;
                var fullName = string.IsNullOrEmpty(t.Namespace) ? t.Name : $"{t.Namespace}.{t.Name}";
                sourceFullNames.Add(fullName);
                if (!csGroups.TryGetValue(fullName, out var list))
                {
                    list = [];
                    csGroups[fullName] = list;
                }
                list.Add(t);
            }
        }

        foreach (var csFile in _csFiles.Values)
        {
            if (!csFile.IsMetadataAssembly) continue;
            for (var i = 0; i < csFile.Types.Count; i++)
            {
                var t = csFile.Types[i];
                if (t.Kind != "class" && t.Kind != "record") continue;
                var fullName = string.IsNullOrEmpty(t.Namespace) ? t.Name : $"{t.Namespace}.{t.Name}";
                if (sourceFullNames.Contains(fullName)) continue;

                if (!csGroups.TryGetValue(fullName, out var list))
                {
                    list = [];
                    csGroups[fullName] = list;
                }
                list.Add(t);
            }
        }

        var pureByFullName = new Dictionary<string, ComponentContract>(csGroups.Count, StringComparer.Ordinal);
        foreach (var kv in csGroups)
        {
            var group = kv.Value;
            if (group.Count == 0) continue;
            var first = group[0];
            if (!IsDerivedFromComponent(first.Namespace, first.Name)) continue;
            pureByFullName[kv.Key] = BuildContractFromPureCSharp(group);
        }

        _cachedPureCSharpByFullName = pureByFullName;
        _cachedPureCSharpVersion = _csMutationVersion;
    }

    private void EnsureContractsBuilt()
    {
        if (_cachedContracts is not null && _cachedContractsVersion == _mutationVersion)
        {
            return;
        }

        EnsurePureCSharpContractsBuilt();

        var pureMap = _cachedPureCSharpByFullName!;
        var contracts = new List<ComponentContract>(_byKey.Count + pureMap.Count);
        var byFullName = new Dictionary<string, List<ComponentContract>>(_byKey.Count + pureMap.Count, StringComparer.Ordinal);
        var byName = new Dictionary<string, List<ComponentContract>>(_byKey.Count + pureMap.Count, StringComparer.Ordinal);
        var wowByKey = new Dictionary<string, ComponentContract>(_byKey.Count, StringComparer.OrdinalIgnoreCase);
        var wowFullNames = new HashSet<string>(StringComparer.Ordinal);

        // 1. All .wowui components (merged with any partial C# fragments + base classes)
        foreach (var kv in _byKey)
        {
            var doc = kv.Value;
            if (string.IsNullOrWhiteSpace(doc.ComponentName)) continue;
            var partials = GetPartialCSharpFragments(doc.Namespace, doc.ComponentName);
            var contract = BuildContractFromWowDocument(doc, partials);
            contracts.Add(contract);
            wowByKey[kv.Key] = contract;
            AddToIndex(byFullName, contract.FullName, contract);
            AddToIndex(byName, contract.Name, contract);
            wowFullNames.Add(contract.FullName);
        }

        // 2. Reuse cached pure C# + PE metadata contracts, skipping any FullName shadowed by a .wowui component
        foreach (var kv in pureMap)
        {
            if (wowFullNames.Contains(kv.Key)) continue;
            var contract = kv.Value;
            contracts.Add(contract);
            AddToIndex(byFullName, contract.FullName, contract);
            AddToIndex(byName, contract.Name, contract);
        }

        _cachedContracts = contracts;
        _cachedContractsByFullName = byFullName;
        _cachedContractsByName = byName;
        _cachedWowContractsByKey = wowByKey;
        _cachedContractsVersion = _mutationVersion;
    }

    private ComponentContract BuildContractFromWowDocument(
        IndexedWowDocument doc,
        IReadOnlyList<IndexedCSharpType> partials)
    {
        var kind = partials.Count > 0 ? ComponentKind.MixedPartial : ComponentKind.WowUi;
        var sourceUris = new List<string> { doc.Uri };
        var seenUris = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { doc.Uri };

        var parameters = new List<ComponentContractMember>();
        var readOnlyProps = new List<ComponentContractMember>();
        var codeBehindMembers = new List<IndexedScriptMember>();
        var seenParamNames = new HashSet<string>(StringComparer.Ordinal);
        var seenReadOnlyNames = new HashSet<string>(StringComparer.Ordinal);

        // 1. @param / @component(...) declarations
        for (var i = 0; i < doc.Params.Count; i++)
        {
            var p = doc.Params[i];
            if (!seenParamNames.Add(p.Name)) continue;
            ClassifyDelegateType(p.TypeName, out var isEvent, out var isAsync, out var isSyncAction);
            parameters.Add(new ComponentContractMember(
                p.Name,
                p.TypeName,
                IsNullable: p.TypeName.TrimEnd().EndsWith('?'),
                IsWritable: true,
                IsEventDelegate: isEvent,
                IsAsyncDelegate: isAsync,
                IsSyncActionDelegate: isSyncAction,
                DefaultExpression: p.DefaultExpression,
                SourceUri: doc.Uri,
                Range: p.Range,
                NameRange: p.NameRange,
                IsFromParam: true));
        }

        // 2. <script> / @component C# members
        for (var i = 0; i < doc.ScriptMembers.Count; i++)
        {
            var m = doc.ScriptMembers[i];
            codeBehindMembers.Add(m);
            ClassifyCSharpMemberForContract(m, doc.Uri, parameters, readOnlyProps, seenParamNames, seenReadOnlyNames);
        }

        // 3. Partial C# code-behind fragments
        var hasAbstract = false;
        var hasStatic = false;
        var hasExplicitCtor = false;
        var hasPublicParamlessCtor = false;
        var hasDefaultSlot = false;
        var hasDynamicSlots = false;
        var staticSlots = new List<IndexedSlot>(doc.Slots.Count);
        var seenSlotNames = new HashSet<string>(StringComparer.Ordinal);

        for (var i = 0; i < doc.Slots.Count; i++)
        {
            var s = doc.Slots[i];
            if (string.IsNullOrEmpty(s.Name))
            {
                hasDefaultSlot = true;
            }
            else if (seenSlotNames.Add(s.Name!))
            {
                staticSlots.Add(s with { SourceUri = doc.Uri });
            }
        }

        var baseTypesQueue = new Queue<(string RawBase, string DeclaringNamespace)>();
        if (!string.IsNullOrWhiteSpace(doc.Ast.BaseType))
        {
            baseTypesQueue.Enqueue((doc.Ast.BaseType!.Trim(), doc.Namespace));
        }

        for (var i = 0; i < partials.Count; i++)
        {
            var part = partials[i];
            if (seenUris.Add(part.Uri)) sourceUris.Add(part.Uri);
            if (part.IsAbstract) hasAbstract = true;
            if (part.IsStatic) hasStatic = true;
            if (part.HasExplicitConstructors)
            {
                hasExplicitCtor = true;
                if (part.HasPublicParameterlessConstructor) hasPublicParamlessCtor = true;
            }
            if (part.HasDefaultSlot) hasDefaultSlot = true;
            if (part.HasDynamicSlots) hasDynamicSlots = true;
            if (part.StaticSlots is not null)
            {
                for (var s = 0; s < part.StaticSlots.Count; s++)
                {
                    var slot = part.StaticSlots[s];
                    if (string.IsNullOrEmpty(slot.Name)) hasDefaultSlot = true;
                    else if (seenSlotNames.Add(slot.Name!)) staticSlots.Add(slot);
                }
            }

            for (var b = 0; b < part.BaseTypes.Count; b++)
            {
                baseTypesQueue.Enqueue((part.BaseTypes[b], part.Namespace));
            }

            for (var m = 0; m < part.Members.Count; m++)
            {
                var mem = part.Members[m];
                codeBehindMembers.Add(mem);
                ClassifyCSharpMemberForContract(mem, part.Uri, parameters, readOnlyProps, seenParamNames, seenReadOnlyNames);
            }
        }

        // 4. Inherited base-class properties & slots (depth <= 8)
        var wowHasKnownSlotMetadata = true;
        CollectInheritedContractMembers(
            doc,
            doc.Namespace,
            baseTypesQueue,
            parameters,
            readOnlyProps,
            codeBehindMembers,
            staticSlots,
            seenParamNames,
            seenReadOnlyNames,
            seenSlotNames,
            ref hasDefaultSlot,
            ref hasDynamicSlots,
            ref wowHasKnownSlotMetadata);

        var constructible = !hasAbstract && !hasStatic && (!hasExplicitCtor || hasPublicParamlessCtor);
        var typeParamCount = doc.Ast.TypeParams.Count;
        if (typeParamCount == 0 && partials.Count > 0)
        {
            typeParamCount = partials[0].TypeParamCount;
        }

        return new ComponentContract(
            kind,
            doc.ComponentName,
            doc.Namespace,
            doc.Uri,
            doc.ComponentRange,
            doc.DeclarationNameRange,
            sourceUris,
            constructible,
            typeParamCount,
            parameters,
            readOnlyProps,
            codeBehindMembers,
            staticSlots,
            hasDefaultSlot,
            hasDynamicSlots,
            doc,
            partials);
    }

    private ComponentContract BuildContractFromPureCSharp(List<IndexedCSharpType> parts)
    {
        var primary = parts[0];
        var sourceUris = new List<string>(parts.Count);
        var seenUris = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var parameters = new List<ComponentContractMember>();
        var readOnlyProps = new List<ComponentContractMember>();
        var allMembers = new List<IndexedScriptMember>();
        var seenParamNames = new HashSet<string>(StringComparer.Ordinal);
        var seenReadOnlyNames = new HashSet<string>(StringComparer.Ordinal);
        var staticSlots = new List<IndexedSlot>();
        var seenSlotNames = new HashSet<string>(StringComparer.Ordinal);
        var baseTypesQueue = new Queue<(string RawBase, string DeclaringNamespace)>();

        var hasAbstract = false;
        var hasStatic = false;
        var hasExplicitCtor = false;
        var hasPublicParamlessCtor = false;
        var hasDefaultSlot = false;
        var hasDynamicSlots = false;
        var hasKnownSlotMetadata = false;
        var typeParamCount = 0;

        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            if (seenUris.Add(part.Uri)) sourceUris.Add(part.Uri);
            if (part.IsAbstract) hasAbstract = true;
            if (part.IsStatic) hasStatic = true;
            if (part.TypeParamCount > typeParamCount) typeParamCount = part.TypeParamCount;
            if (part.HasExplicitConstructors)
            {
                hasExplicitCtor = true;
                if (part.HasPublicParameterlessConstructor) hasPublicParamlessCtor = true;
            }
            if (!part.IsMetadata || part.HasKnownSlotMetadata)
            {
                hasKnownSlotMetadata = true;
                if (part.HasDefaultSlot) hasDefaultSlot = true;
                if (part.HasDynamicSlots) hasDynamicSlots = true;
            }
            if (part.StaticSlots is not null)
            {
                for (var s = 0; s < part.StaticSlots.Count; s++)
                {
                    var slot = part.StaticSlots[s];
                    if (string.IsNullOrEmpty(slot.Name)) hasDefaultSlot = true;
                    else if (seenSlotNames.Add(slot.Name!)) staticSlots.Add(slot);
                }
            }
            for (var b = 0; b < part.BaseTypes.Count; b++)
            {
                baseTypesQueue.Enqueue((part.BaseTypes[b], part.Namespace));
            }
            for (var m = 0; m < part.Members.Count; m++)
            {
                var mem = part.Members[m];
                allMembers.Add(mem);
                ClassifyCSharpMemberForContract(mem, part.Uri, parameters, readOnlyProps, seenParamNames, seenReadOnlyNames);
            }
        }

        CollectInheritedContractMembers(
            fromDoc: null,
            primary.Namespace,
            baseTypesQueue,
            parameters,
            readOnlyProps,
            allMembers,
            staticSlots,
            seenParamNames,
            seenReadOnlyNames,
            seenSlotNames,
            ref hasDefaultSlot,
            ref hasDynamicSlots,
            ref hasKnownSlotMetadata);

        // External PE assemblies compiled without [WowDeclaredSlots] do not carry closed-world slot metadata:
        // keep inferred *Slot completions available while disabling false-positive WOW030 diagnostics.
        if (!hasKnownSlotMetadata)
        {
            hasDefaultSlot = true;
            hasDynamicSlots = true;
        }

        var constructible = !hasAbstract && !hasStatic && (!hasExplicitCtor || hasPublicParamlessCtor);

        return new ComponentContract(
            ComponentKind.PureCSharp,
            primary.Name,
            primary.Namespace,
            primary.Uri,
            primary.Range,
            primary.NameRange,
            sourceUris,
            constructible,
            typeParamCount,
            parameters,
            readOnlyProps,
            allMembers,
            staticSlots,
            hasDefaultSlot,
            hasDynamicSlots,
            wowDocument: null,
            parts);
    }

    private void CollectInheritedContractMembers(
        IndexedWowDocument? fromDoc,
        string originNamespace,
        Queue<(string RawBase, string DeclaringNamespace)> baseTypesQueue,
        List<ComponentContractMember> parameters,
        List<ComponentContractMember> readOnlyProps,
        List<IndexedScriptMember> allMembers,
        List<IndexedSlot> staticSlots,
        HashSet<string> seenParamNames,
        HashSet<string> seenReadOnlyNames,
        HashSet<string> seenSlotNames,
        ref bool hasDefaultSlot,
        ref bool hasDynamicSlots,
        ref bool hasKnownSlotMetadata)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        // The same base may be reached via differently spelled names (e.g. "ArcComponentBase" from a .wowui
        // @inherits and "WowUI.ArcDesign.ArcComponentBase" from PE metadata); dedupe on the resolved identity
        // so its members are only collected once.
        var visitedResolved = new HashSet<string>(StringComparer.Ordinal);
        var depth = 0;
        while (baseTypesQueue.Count > 0 && depth < 8)
        {
            depth++;
            var levelCount = baseTypesQueue.Count;
            for (var l = 0; l < levelCount; l++)
            {
                var (rawBase, declaringNs) = baseTypesQueue.Dequeue();
                var simple = StripTypeDecorators(rawBase);
                if (string.IsNullOrEmpty(simple)) continue;

                var explicitNs = ExtractQualifiedNamespace(rawBase);
                var visitKey = explicitNs is not null ? explicitNs + "." + simple : simple;
                if (!visited.Add(visitKey)) continue;

                var isFrameworkBase = KnownComponentBaseTypes.Contains(simple);

                // Check .wowui base component first (framework component bases are pure C# classes)
                if (!isFrameworkBase)
                {
                    foreach (var wowDoc in _byKey.Values)
                    {
                        if (!string.Equals(wowDoc.ComponentName, simple, StringComparison.Ordinal)) continue;
                        var nsMatches = explicitNs is not null
                            ? string.Equals(wowDoc.Namespace, explicitNs, StringComparison.Ordinal)
                            : string.IsNullOrEmpty(originNamespace)
                              || string.Equals(wowDoc.Namespace, declaringNs, StringComparison.Ordinal)
                              || string.Equals(wowDoc.Namespace, originNamespace, StringComparison.Ordinal)
                              || (fromDoc is not null && fromDoc.Ast.Usings.Contains(wowDoc.Namespace));
                        if (nsMatches)
                        {
                            if (!visitedResolved.Add("wow:" + wowDoc.Namespace + "." + wowDoc.ComponentName)) break;
                            for (var p = 0; p < wowDoc.Params.Count; p++)
                            {
                                var pr = wowDoc.Params[p];
                                if (!seenParamNames.Add(pr.Name)) continue;
                                ClassifyDelegateType(pr.TypeName, out var isEvent, out var isAsync, out var isSyncAction);
                                parameters.Add(new ComponentContractMember(
                                    pr.Name,
                                    pr.TypeName,
                                    pr.TypeName.TrimEnd().EndsWith('?'),
                                    IsWritable: true,
                                    isEvent,
                                    isAsync,
                                    isSyncAction,
                                    pr.DefaultExpression,
                                    wowDoc.Uri,
                                    pr.Range,
                                    pr.NameRange,
                                    IsFromParam: true));
                            }
                            if (!string.IsNullOrWhiteSpace(wowDoc.Ast.BaseType))
                            {
                                baseTypesQueue.Enqueue((wowDoc.Ast.BaseType!.Trim(), wowDoc.Namespace));
                            }
                            break;
                        }
                    }
                }

                // Check C# base class fragments (including framework component bases such as ArcComponentBase /
                // AntComponentBase / AdmComponentBase so inherited public properties like AriaLabel, AriaHelpText,
                // AriaRole, AriaHidden, and Config are recognized as valid template parameters).
                var baseParts = ResolveAllCSharpTypeParts(fromDoc, rawBase, preferredNamespace: declaringNs);
                if (baseParts.Count > 0 && !visitedResolved.Add("cs:" + baseParts[0].Namespace + "." + baseParts[0].Name))
                {
                    continue;
                }
                for (var p = 0; p < baseParts.Count; p++)
                {
                    var bp = baseParts[p];
                    // Framework base classes provide slot infrastructure (DefaultSlot/GetSlot/MountSlot) rather than
                    // component-level slot contracts; avoid propagating their infrastructure slot heuristics so
                    // concrete component WOW030 slot checks remain exact.
                    if (!isFrameworkBase)
                    {
                        if (!bp.IsMetadata || bp.HasKnownSlotMetadata)
                        {
                            hasKnownSlotMetadata = true;
                            if (bp.HasDefaultSlot) hasDefaultSlot = true;
                            if (bp.HasDynamicSlots) hasDynamicSlots = true;
                        }
                        if (bp.StaticSlots is not null)
                        {
                            for (var s = 0; s < bp.StaticSlots.Count; s++)
                            {
                                var slot = bp.StaticSlots[s];
                                if (string.IsNullOrEmpty(slot.Name)) hasDefaultSlot = true;
                                else if (seenSlotNames.Add(slot.Name!)) staticSlots.Add(slot);
                            }
                        }
                    }

                    for (var m = 0; m < bp.Members.Count; m++)
                    {
                        var mem = bp.Members[m];
                        allMembers.Add(mem);
                        ClassifyCSharpMemberForContract(mem, bp.Uri, parameters, readOnlyProps, seenParamNames, seenReadOnlyNames);
                    }

                    for (var b = 0; b < bp.BaseTypes.Count; b++)
                    {
                        baseTypesQueue.Enqueue((bp.BaseTypes[b], bp.Namespace));
                    }
                }
            }
        }
    }

    private static void ClassifyCSharpMemberForContract(
        IndexedScriptMember member,
        string sourceUri,
        List<ComponentContractMember> parameters,
        List<ComponentContractMember> readOnlyProps,
        HashSet<string> seenParamNames,
        HashSet<string> seenReadOnlyNames)
    {
        if (member.Kind != ScriptMemberKind.Property) return;
        if (!member.IsPublic || member.IsStatic) return;
        if (FrameworkInternalProperties.Contains(member.Name)) return;

        ClassifyDelegateType(member.TypeName, out var isEvent, out var isAsync, out var isSyncAction);
        var contractMember = new ComponentContractMember(
            member.Name,
            member.TypeName,
            IsNullable: member.TypeName.TrimEnd().EndsWith('?'),
            IsWritable: member.IsWritable,
            IsEventDelegate: isEvent,
            IsAsyncDelegate: isAsync,
            IsSyncActionDelegate: isSyncAction,
            DefaultExpression: member.DefaultExpression,
            SourceUri: member.SourceUri ?? sourceUri,
            Range: member.Range,
            NameRange: member.NameRange,
            IsFromParam: false);

        if (member.IsWritable)
        {
            if (seenParamNames.Add(member.Name))
            {
                parameters.Add(contractMember);
            }
        }
        else if (member.IsReadOnlyProperty)
        {
            if (!seenParamNames.Contains(member.Name) && seenReadOnlyNames.Add(member.Name))
            {
                readOnlyProps.Add(contractMember);
            }
        }
    }

    internal static void ClassifyDelegateType(
        string rawTypeName,
        out bool isEventDelegate,
        out bool isAsyncDelegate,
        out bool isSyncActionDelegate)
    {
        isEventDelegate = false;
        isAsyncDelegate = false;
        isSyncActionDelegate = false;

        if (string.IsNullOrWhiteSpace(rawTypeName)) return;
        var norm = NormalizeDelegateTypeString(rawTypeName);

        if (norm is "Action" or "Action<RoutedEvent>")
        {
            isEventDelegate = true;
            isSyncActionDelegate = true;
            return;
        }

        if (norm is "Func<Task>" or "Func<ValueTask>" or
            "Func<RoutedEvent,Task>" or "Func<RoutedEvent,ValueTask>" or
            "Func<CancellationToken,Task>" or "Func<CancellationToken,ValueTask>")
        {
            isEventDelegate = true;
            isAsyncDelegate = true;
            return;
        }

        if (norm.StartsWith("Action<", StringComparison.Ordinal) ||
            norm.StartsWith("Func<", StringComparison.Ordinal) ||
            norm is "EventHandler" ||
            norm.StartsWith("EventHandler<", StringComparison.Ordinal))
        {
            isEventDelegate = true;
        }
    }

    private static string NormalizeDelegateTypeString(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        for (var i = 0; i < raw.Length; i++)
        {
            var c = raw[i];
            if (!char.IsWhiteSpace(c)) sb.Append(c);
        }
        var s = sb.ToString().TrimEnd('?');
        s = s.Replace("global::", string.Empty, StringComparison.Ordinal)
             .Replace("System.Threading.Tasks.", string.Empty, StringComparison.Ordinal)
             .Replace("System.Threading.", string.Empty, StringComparison.Ordinal)
             .Replace("WowUI.Core.", string.Empty, StringComparison.Ordinal)
             .Replace("System.", string.Empty, StringComparison.Ordinal);
        return s;
    }

    private bool IsDerivedFromComponent(string @namespace, string typeName)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<(string Ns, string Name)>();
        queue.Enqueue((@namespace, typeName));
        var depth = 0;

        while (queue.Count > 0 && depth <= 8)
        {
            depth++;
            var count = queue.Count;
            for (var i = 0; i < count; i++)
            {
                var (ns, name) = queue.Dequeue();
                var simple = StripTypeDecorators(name);
                if (string.IsNullOrEmpty(simple)) continue;
                if (KnownComponentBaseTypes.Contains(simple)) return true;
                if (!visited.Add(ns + "|" + simple)) continue;

                // Check matching C# partial fragments
                if (_csTypesByName.TryGetValue(simple, out var candidates))
                {
                    var matchedNs = FilterByNamespace(candidates, ns);
                    var toInspect = matchedNs.Count > 0 ? matchedNs : candidates;
                    for (var c = 0; c < toInspect.Count; c++)
                    {
                        var bt = toInspect[c].BaseTypes;
                        for (var b = 0; b < bt.Count; b++)
                        {
                            var bSimple = StripTypeDecorators(bt[b]);
                            if (KnownComponentBaseTypes.Contains(bSimple)) return true;
                            queue.Enqueue((toInspect[c].Namespace, bSimple));
                        }
                    }
                }
            }
        }

        return false;
    }

    private List<ComponentContract> FindContractsByFullName(string fullName)
    {
        EnsureContractsBuilt();
        return _cachedContractsByFullName!.TryGetValue(fullName.Trim(), out var list) ? list : [];
    }

    private ComponentContract? FindSingleLegacyWowContract(string simpleName)
    {
        EnsureContractsBuilt();
        if (!_cachedContractsByName!.TryGetValue(simpleName, out var list)) return null;
        ComponentContract? match = null;
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i].WowDocument is null) continue;
            if (match is not null) return null; // Ambiguous
            match = list[i];
        }
        return match;
    }

    private static void AddUniqueContract(List<ComponentContract> list, ComponentContract item)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i].FullName, item.FullName, StringComparison.Ordinal) &&
                string.Equals(list[i].PrimaryUri, item.PrimaryUri, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }
        list.Add(item);
    }

    private static void AddToIndex(Dictionary<string, List<ComponentContract>> map, string key, ComponentContract item)
    {
        if (!map.TryGetValue(key, out var list))
        {
            list = [];
            map[key] = list;
        }
        list.Add(item);
    }

    private static List<IndexedCSharpType> FilterByNamespace(List<IndexedCSharpType> candidates, string ns)
    {
        var result = new List<IndexedCSharpType>();
        for (var i = 0; i < candidates.Count; i++)
        {
            if (string.Equals(candidates[i].Namespace, ns, StringComparison.Ordinal))
            {
                result.Add(candidates[i]);
            }
        }
        return result;
    }

    // =========================================================================
    // Directory enumeration & file indexing helpers
    // =========================================================================

    private static void CollectWorkspaceFiles(
        string dir,
        List<string> wowFiles,
        List<string> csFiles,
        List<string> styleFiles,
        List<string> svgFiles)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(dir))
            {
                if (IsWowUiPath(file))
                {
                    wowFiles.Add(file);
                }
                else if (IsCSharpPath(file))
                {
                    var fileName = Path.GetFileName(file);
                    if (!fileName.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) &&
                        !fileName.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase))
                    {
                        csFiles.Add(file);
                    }
                }
                else if (IsStylePath(file))
                {
                    styleFiles.Add(file);
                }
                else if (IsSvgPath(file))
                {
                    svgFiles.Add(file);
                }
            }

            foreach (var sub in Directory.EnumerateDirectories(dir))
            {
                var name = Path.GetFileName(sub);
                if (SkippedDirectories.Contains(name)) continue;
                CollectWorkspaceFiles(sub, wowFiles, csFiles, styleFiles, svgFiles);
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

    private IndexedCSharpFile IndexCSharpDocumentCore(string uri, string originalPath, string source, bool isOpenBuffer)
    {
        var key = NormalizeKey(originalPath);
        RemoveCSharpFileByKey(key);

        var buffer = new IncrementalTextBuffer(source);
        var ns = ExtractCSharpNamespace(source);
        ExtractCSharpUsings(source, out var usings, out var aliases);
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

        var entry = new IndexedCSharpFile(uri, originalPath, key, source, ns, usings, aliases, types, isOpenBuffer);
        _csFiles[key] = entry;
        return entry;
    }

    private void RemoveCSharpFileByKey(string key)
    {
        if (!_csFiles.TryGetValue(key, out var prev)) return;
        _csFiles.Remove(key);

        for (var i = 0; i < prev.Types.Count; i++)
        {
            var t = prev.Types[i];
            if (_csTypesByName.TryGetValue(t.Name, out var list))
            {
                for (var j = list.Count - 1; j >= 0; j--)
                {
                    if (string.Equals(NormalizeKey(list[j].Uri), key, StringComparison.OrdinalIgnoreCase))
                    {
                        list.RemoveAt(j);
                    }
                }
                if (list.Count == 0)
                {
                    _csTypesByName.Remove(t.Name);
                }
            }
        }
    }

    private IndexedStyleFile IndexStyleDocumentCore(string uri, string originalPath, string source, bool isOpenBuffer)
    {
        var key = NormalizeKey(originalPath);
        var lang = originalPath.EndsWith(".less", StringComparison.OrdinalIgnoreCase) ? "less" : "css";
        var buffer = new IncrementalTextBuffer(source);
        var vars = new List<IndexedLessVariable>();
        var mixins = new List<IndexedLessMixin>();
        if (source.Length > 0)
        {
            ScanLessSymbolsInSlice(buffer, 0, source.Length, vars, mixins);
        }

        var entry = new IndexedStyleFile(uri, originalPath, key, lang, source, isOpenBuffer, vars, mixins);
        _styleFiles[key] = entry;
        return entry;
    }

    private IndexedSvgDocument IndexSvgDocumentCore(string uri, string originalPath, string source, bool isOpenBuffer)
    {
        var key = NormalizeKey(originalPath);
        if (isOpenBuffer)
        {
            _openSvgBuffers[key] = source;
        }
        else
        {
            _openSvgBuffers.Remove(key);
        }

        var parsed = SvgAssetParser.Parse(originalPath, source);
        var fullTypeName = BuildGeneratedSvgFullTypeName(key, out var derivedExportName);
        var entry = new IndexedSvgDocument(
            uri,
            originalPath,
            key,
            source,
            isOpenBuffer,
            parsed,
            derivedExportName,
            fullTypeName);
        _svgByKey[key] = entry;
        return entry;
    }

    public static ComponentContract BuildSvgComponentContract(IndexedSvgDocument svgDoc, string exposedName)
    {
        var svg = svgDoc.Document;
        var zeroRange = new LspRange(new LspPosition(0, 0), new LspPosition(0, 0));
        var defaultSizeExpr = FormatSvgFloatLiteral(ResolveDefaultSvgSize(svg));

        var parameters = new ComponentContractMember[]
        {
            new("Size", "float", IsNullable: false, IsWritable: true, IsEventDelegate: false, IsAsyncDelegate: false, IsSyncActionDelegate: false, defaultSizeExpr, svgDoc.Uri, zeroRange, zeroRange, IsFromParam: false),
            new("Width", "float?", IsNullable: true, IsWritable: true, IsEventDelegate: false, IsAsyncDelegate: false, IsSyncActionDelegate: false, DefaultExpression: null, svgDoc.Uri, zeroRange, zeroRange, IsFromParam: false),
            new("Height", "float?", IsNullable: true, IsWritable: true, IsEventDelegate: false, IsAsyncDelegate: false, IsSyncActionDelegate: false, DefaultExpression: null, svgDoc.Uri, zeroRange, zeroRange, IsFromParam: false),
            new("Color", "ColorRgba?", IsNullable: true, IsWritable: true, IsEventDelegate: false, IsAsyncDelegate: false, IsSyncActionDelegate: false, DefaultExpression: null, svgDoc.Uri, zeroRange, zeroRange, IsFromParam: false),
            new("Rotate", "float", IsNullable: false, IsWritable: true, IsEventDelegate: false, IsAsyncDelegate: false, IsSyncActionDelegate: false, DefaultExpression: "0f", svgDoc.Uri, zeroRange, zeroRange, IsFromParam: false),
            new("ClassName", "string?", IsNullable: true, IsWritable: true, IsEventDelegate: false, IsAsyncDelegate: false, IsSyncActionDelegate: false, DefaultExpression: null, svgDoc.Uri, zeroRange, zeroRange, IsFromParam: false),
            new("OnClick", "Action?", IsNullable: true, IsWritable: true, IsEventDelegate: true, IsAsyncDelegate: false, IsSyncActionDelegate: true, DefaultExpression: null, svgDoc.Uri, zeroRange, zeroRange, IsFromParam: false)
        };

        return new ComponentContract(
            ComponentKind.SvgAsset,
            exposedName,
            SvgGeneratedNamespace,
            svgDoc.Uri,
            zeroRange,
            zeroRange,
            [svgDoc.Uri],
            hasParameterlessConstructor: true,
            typeParamCount: 0,
            parameters,
            readOnlyProperties: [],
            codeBehindMembers: [],
            staticSlots: [],
            hasDefaultSlot: false,
            hasDynamicSlots: false,
            wowDocument: null,
            partialCSharpTypes: [],
            svgDocument: svgDoc,
            fullNameOverride: svgDoc.GeneratedFullTypeName);
    }

    internal static string BuildGeneratedSvgFullTypeName(string normalizedPath, out string derivedName)
    {
        derivedName = SvgAssetParser.DeriveComponentNameFromFilePath(normalizedPath);
        var hash = ComputePathHash(normalizedPath);
        return $"{SvgGeneratedNamespace}.{derivedName}_{hash:x8}";
    }

    internal static uint ComputePathHash(string? filePath)
    {
        if (string.IsNullOrEmpty(filePath))
        {
            return 0u;
        }

        uint hash = 2166136261u;
        for (var i = 0; i < filePath.Length; i++)
        {
            var c = filePath[i];
            if (c == '\\') c = '/';
            hash ^= char.ToLowerInvariant(c);
            hash *= 16777619u;
        }
        return hash;
    }

    private static float ResolveDefaultSvgSize(SvgAssetDocument svg)
    {
        var vw = svg.ViewBoxWidth > 0f && !float.IsNaN(svg.ViewBoxWidth) && !float.IsInfinity(svg.ViewBoxWidth)
            ? svg.ViewBoxWidth
            : 24f;
        var vh = svg.ViewBoxHeight > 0f && !float.IsNaN(svg.ViewBoxHeight) && !float.IsInfinity(svg.ViewBoxHeight)
            ? svg.ViewBoxHeight
            : 24f;

        if (svg.ExplicitWidth.HasValue && svg.ExplicitWidth.Value > 0f &&
            svg.ExplicitHeight.HasValue && svg.ExplicitHeight.Value > 0f)
        {
            return Math.Max(svg.ExplicitWidth.Value, svg.ExplicitHeight.Value);
        }
        if (svg.ExplicitWidth.HasValue && svg.ExplicitWidth.Value > 0f)
        {
            return svg.ExplicitWidth.Value;
        }
        if (svg.ExplicitHeight.HasValue && svg.ExplicitHeight.Value > 0f)
        {
            return svg.ExplicitHeight.Value;
        }
        return Math.Max(vw, vh);
    }

    private static string FormatSvgFloatLiteral(float value)
    {
        if (float.IsNaN(value) || float.IsInfinity(value) || value == 0f)
        {
            return "0f";
        }
        return value.ToString("0.####", CultureInfo.InvariantCulture) + "f";
    }

    internal static bool IsWowUiPath(string path) => path.EndsWith(".wowui", StringComparison.OrdinalIgnoreCase);
    internal static bool IsCSharpPath(string path) => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
    internal static bool IsStylePath(string path)
        => path.EndsWith(".css", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".less", StringComparison.OrdinalIgnoreCase);
    internal static bool IsSvgPath(string path) => path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase);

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

    internal static string ToUri(string pathOrUri)
    {
        if (string.IsNullOrWhiteSpace(pathOrUri)) return string.Empty;
        if (pathOrUri.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            return pathOrUri;
        }

        var norm = WowUiPathResolver.NormalizePath(pathOrUri);
        if (norm.Length >= 2 && char.IsAsciiLetter(norm[0]) && norm[1] == ':')
        {
            try
            {
                return new Uri(norm.Replace('/', Path.DirectorySeparatorChar)).AbsoluteUri;
            }
            catch (UriFormatException)
            {
                return "file:///" + norm;
            }
        }
        if (norm.StartsWith('/'))
        {
            return "file://" + norm;
        }
        return "file:///" + norm;
    }

    internal static string NormalizeKey(string uriOrPath)
    {
        var local = TryToLocalPath(uriOrPath);
        if (!string.IsNullOrEmpty(local))
        {
            return WowUiPathResolver.NormalizePath(local);
        }
        return WowUiPathResolver.NormalizePath(uriOrPath);
    }

    internal static string StripTypeDecorators(string rawTypeName)
    {
        if (string.IsNullOrWhiteSpace(rawTypeName)) return string.Empty;
        var s = rawTypeName.Trim();
        if (s.StartsWith("global::", StringComparison.Ordinal)) s = s.Substring(8);
        var lt = s.IndexOf('<');
        if (lt >= 0) s = s.Substring(0, lt);
        var br = s.IndexOf('[');
        if (br >= 0) s = s.Substring(0, br);
        s = s.TrimEnd('?', ' ');
        var dot = s.LastIndexOf('.');
        if (dot >= 0 && dot + 1 < s.Length) s = s.Substring(dot + 1);
        return s.Trim();
    }

    private static string? ExtractQualifiedNamespace(string rawTypeName)
    {
        if (string.IsNullOrWhiteSpace(rawTypeName)) return null;
        var s = rawTypeName.Trim();
        if (s.StartsWith("global::", StringComparison.Ordinal)) s = s.Substring(8);
        var lt = s.IndexOf('<');
        if (lt >= 0) s = s.Substring(0, lt);
        var br = s.IndexOf('[');
        if (br >= 0) s = s.Substring(0, br);
        s = s.TrimEnd('?', ' ');
        var dot = s.LastIndexOf('.');
        if (dot <= 0) return null;
        var ns = s.Substring(0, dot).Trim();
        return ns.Length > 0 ? ns : null;
    }

    // =========================================================================
    // IndexedWowDocument builder
    // =========================================================================

    private static IndexedWowDocument BuildIndexedDocument(
        string uri,
        string filePath,
        string normalizedPath,
        string sourceText,
        bool isOpenBuffer,
        IncrementalTextBuffer buffer,
        WowUiDocument ast)
    {
        var declNameRange = !ast.ComponentNameSpan.IsEmpty
            ? SpanToRange(buffer, ast.ComponentNameSpan)
            : (!ast.NamespaceSpan.IsEmpty
                ? SpanToRange(buffer, ast.NamespaceSpan)
                : (ast.TemplateRoot is not null && !ast.TemplateRoot.TagSpan.IsEmpty
                    ? SpanToRange(buffer, ast.TemplateRoot.TagSpan)
                    : new LspRange(new LspPosition(0, 0), new LspPosition(0, 0))));

        var componentRange = ast.SyntaxKind == WowComponentSyntaxKind.ComponentDeclaration && !ast.ComponentNameSpan.IsEmpty
            ? declNameRange
            : (!ast.NamespaceSpan.IsEmpty
                ? SpanToRange(buffer, ast.NamespaceSpan)
                : declNameRange);

        var indexedParams = new List<IndexedParam>(ast.Params.Count);
        for (var i = 0; i < ast.Params.Count; i++)
        {
            var p = ast.Params[i];
            var fullRange = !p.Span.IsEmpty
                ? SpanToRange(buffer, p.Span)
                : new LspRange(new LspPosition(Math.Max(0, p.Line - 1), 0), new LspPosition(Math.Max(0, p.Line - 1), p.PropertyName.Length));
            var nameRange = !p.NameSpan.IsEmpty
                ? SpanToRange(buffer, p.NameSpan)
                : (FindIdentifierRangeWithin(buffer, p.Span, p.PropertyName) ?? fullRange);
            LspRange? typeRange = !p.TypeSpan.IsEmpty ? SpanToRange(buffer, p.TypeSpan) : null;
            indexedParams.Add(new IndexedParam(p.PropertyName, p.TypeName, p.DefaultExpression, fullRange, nameRange, typeRange));
        }

        var scriptMembers = new List<IndexedScriptMember>();
        var nestedTypes = new List<IndexedCSharpType>();
        ScanScriptMembers(uri, ast.Namespace, buffer, ast, scriptMembers, nestedTypes);

        var lessVars = new List<IndexedLessVariable>();
        var lessMixins = new List<IndexedLessMixin>();
        if (!ast.StyleSpan.IsEmpty && ast.StyleSpan.Length > 0)
        {
            ScanLessSymbolsInSlice(buffer, ast.StyleSpan.StartOffset, Math.Min(ast.StyleSpan.EndOffset, buffer.Length), lessVars, lessMixins);
        }

        var slots = new List<IndexedSlot>();
        var loopVars = new List<IndexedLoopVariable>();
        CollectTemplateSymbols(uri, buffer, ast.TemplateRootNodes, slots, loopVars);

        return new IndexedWowDocument(
            uri,
            filePath,
            normalizedPath,
            sourceText,
            isOpenBuffer,
            ast,
            componentRange,
            declNameRange,
            indexedParams,
            scriptMembers,
            lessVars,
            lessMixins,
            slots,
            loopVars,
            nestedTypes);
    }

    private static void CollectTemplateSymbols(
        string uri,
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
                    slots.Add(new IndexedSlot(slot.Name, SpanToRange(buffer, !slot.NameSpan.IsEmpty ? slot.NameSpan : slot.TagSpan), uri));
                    CollectTemplateSymbols(uri, buffer, slot.FallbackChildren, slots, loopVars);
                    break;
                case WowTemplateElement elem:
                    if (elem.IsSlotOutlet)
                    {
                        elem.Attributes.TryGetValue("name", out var slotName);
                        slots.Add(new IndexedSlot(slotName, SpanToRange(buffer, elem.TagSpan), uri));
                    }
                    CollectTemplateSymbols(uri, buffer, elem.ChildNodes, slots, loopVars);
                    break;
                case WowIfNode ifNode:
                    for (var b = 0; b < ifNode.Branches.Count; b++)
                    {
                        CollectTemplateSymbols(uri, buffer, ifNode.Branches[b].Body, slots, loopVars);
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
                    CollectTemplateSymbols(uri, buffer, forNode.Body, slots, loopVars);
                    break;
                case WowSwitchNode switchNode:
                    for (var c = 0; c < switchNode.Cases.Count; c++)
                    {
                        CollectTemplateSymbols(uri, buffer, switchNode.Cases[c].Body, slots, loopVars);
                    }
                    break;
            }
        }
    }

    // =========================================================================
    // Zero-reflection <script> & workspace .cs C# member/type scanner
    // =========================================================================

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

    private static void ExtractCSharpUsings(
        string source,
        out List<string> usings,
        out Dictionary<string, string> aliases)
    {
        usings = [];
        aliases = new Dictionary<string, string>(StringComparer.Ordinal);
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
            if (source[pos] == '[')
            {
                SkipBalanced(source, ref pos, end, '[', ']');
                continue;
            }
            if (IsIdentStart(source[pos]))
            {
                var start = pos;
                while (pos < end && IsIdentPart(source[pos])) pos++;
                var word = source.Substring(start, pos - start);
                if (word == "global")
                {
                    SkipCSharpTrivia(source, ref pos, end);
                    var nextStart = pos;
                    while (pos < end && IsIdentPart(source[pos])) pos++;
                    word = source.Substring(nextStart, pos - nextStart);
                }

                if (word == "using")
                {
                    SkipCSharpTrivia(source, ref pos, end);
                    var stmtStart = pos;
                    while (pos < end && source[pos] != ';' && source[pos] != '\n') pos++;
                    var raw = source.Substring(stmtStart, pos - stmtStart).Trim();
                    if (pos < end && source[pos] == ';') pos++;

                    if (raw.StartsWith("static ", StringComparison.Ordinal)) continue;
                    var eq = raw.IndexOf('=');
                    if (eq > 0)
                    {
                        var alias = raw.Substring(0, eq).Trim();
                        var target = raw.Substring(eq + 1).Trim();
                        if (alias.Length > 0 && target.Length > 0)
                        {
                            aliases[alias] = target;
                        }
                    }
                    else if (raw.Length > 0 && !raw.Contains('(', StringComparison.Ordinal))
                    {
                        usings.Add(raw);
                    }
                    continue;
                }

                if (word is "class" or "struct" or "interface" or "enum" or "record")
                {
                    break;
                }
            }
            pos++;
        }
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
        bool dummyExplicit = false, dummyParamless = false;
        ScanCSharpRegionCore(uri, ns, buffer, baseStart, end, members, types, enclosingTypeName, depth, ref dummyExplicit, ref dummyParamless);
    }

    private static void ScanCSharpRegionCore(
        string uri,
        string ns,
        IncrementalTextBuffer buffer,
        int baseStart,
        int end,
        List<IndexedScriptMember> members,
        List<IndexedCSharpType> types,
        string? enclosingTypeName,
        int depth,
        ref bool hasExplicitConstructors,
        ref bool hasPublicParameterlessConstructor)
    {
        if (depth > 4) return;
        var src = buffer.Text;
        var pos = baseStart;

        while (pos < end)
        {
            SkipCSharpTrivia(src, ref pos, end);
            if (pos >= end) break;

            if (src[pos] == '#')
            {
                while (pos < end && src[pos] != '\n') pos++;
                continue;
            }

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
            var assignPos = -1;
            var sawLambdaArrow = false;
            var sawColon = false;
            var firstParenIdx = -1;
            var firstParenCloseIdx = -1;
            var firstBraceIdx = -1;
            var bodyCloseIdx = -1;
            var declEnd = pos;
            var typeArgCountAfterName = 0;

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
                        assignPos = pos;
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

                        var peek = pos;
                        SkipCSharpTrivia(src, ref peek, end);
                        if (peek < end && src[peek] == '=')
                        {
                            assignPos = peek;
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
                        firstParenCloseIdx = pos > firstParenIdx && src[pos - 1] == ')' ? pos - 1 : pos;
                        continue;
                    }
                }

                if (!sawAssign && !sawColon && firstParenIdx < 0)
                {
                    if (c == '<')
                    {
                        if (angleDepth == 0)
                        {
                            typeArgCountAfterName = 1;
                        }
                        angleDepth++;
                        pos++;
                        continue;
                    }
                    if (c == ',' && angleDepth == 1)
                    {
                        typeArgCountAfterName++;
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
                        typeArgCountAfterName = 0;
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

            if (headerTokens[0].Text is "using" or "global" or "namespace")
            {
                continue;
            }

            var isPublic = false;
            var isStatic = false;
            var isAbstract = false;
            var isPartial = false;
            for (var i = 0; i < headerTokens.Count; i++)
            {
                var tok = headerTokens[i].Text;
                if (tok == "public") isPublic = true;
                else if (tok is "static" or "const") isStatic = true;
                else if (tok == "abstract") isAbstract = true;
                else if (tok == "partial") isPartial = true;
            }

            // Type declaration: record / class / struct / enum / interface
            var typeKeywordIdx = -1;
            for (var i = 0; i < headerTokens.Count; i++)
            {
                var t = headerTokens[i].Text;
                if (t is "record" or "class" or "struct" or "enum" or "interface")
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
                        EndOffset: declEnd,
                        IsPublic: isPublic,
                        IsStatic: isStatic,
                        SourceUri: uri));

                    var nestedMembers = new List<IndexedScriptMember>();
                    var typeExplicitCtor = false;
                    var typePublicParamlessCtor = false;
                    var typeSlots = new List<IndexedSlot>();
                    var typeHasDefaultSlot = false;
                    var typeHasDynamicSlots = false;

                    // Primary constructor check on class/record: e.g. `public class Foo(int x)`
                    if ((typeKind == "class" || typeKind == "record") && firstParenIdx >= 0 && firstParenIdx < headerEnd)
                    {
                        typeExplicitCtor = true;
                        if (AreAllConstructorParamsOptional(src, firstParenIdx + 1, firstParenCloseIdx))
                        {
                            typePublicParamlessCtor = true;
                        }
                    }

                    if (firstBraceIdx >= 0 && bodyCloseIdx > firstBraceIdx)
                    {
                        if (typeKind == "enum")
                        {
                            ScanEnumMembers(uri, buffer, src, firstBraceIdx + 1, bodyCloseIdx, typeTok.Text, nestedMembers);
                        }
                        else
                        {
                            ScanCSharpRegionCore(
                                uri,
                                ns,
                                buffer,
                                firstBraceIdx + 1,
                                bodyCloseIdx,
                                nestedMembers,
                                types,
                                enclosingTypeName: typeTok.Text,
                                depth: depth + 1,
                                ref typeExplicitCtor,
                                ref typePublicParamlessCtor);
                            ScanCSharpBodyForSlots(uri, buffer, src, firstBraceIdx + 1, bodyCloseIdx, typeSlots, out typeHasDefaultSlot, out typeHasDynamicSlots);
                        }
                    }

                    if (typeKind == "record" && firstParenIdx >= 0 && firstParenIdx < headerEnd)
                    {
                        ScanRecordPrimaryConstructorProps(uri, buffer, src, firstParenIdx, headerEnd, typeTok.Text, nestedMembers);
                    }

                    var finalHasParamless = !isAbstract && !isStatic && (!typeExplicitCtor || typePublicParamlessCtor);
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
                        Members: nestedMembers,
                        IsAbstract: isAbstract,
                        IsStatic: isStatic,
                        IsPartial: isPartial,
                        TypeParamCount: typeArgCountAfterName,
                        HasExplicitConstructors: typeExplicitCtor,
                        HasPublicParameterlessConstructor: finalHasParamless,
                        StaticSlots: typeSlots.Count > 0 ? typeSlots : null,
                        HasDefaultSlot: typeHasDefaultSlot,
                        HasDynamicSlots: typeHasDynamicSlots));
                }
                continue;
            }

            var nameToken = headerTokens[^1];
            if (CSharpModifiers.Contains(nameToken.Text) || CSharpKeywords.Contains(nameToken.Text))
            {
                continue;
            }

            // Constructor inside a class (`public SaveButton(...)`)
            if (enclosingTypeName is not null &&
                firstParenIdx >= 0 &&
                string.Equals(nameToken.Text, enclosingTypeName, StringComparison.Ordinal))
            {
                if (!isStatic)
                {
                    hasExplicitConstructors = true;
                    if (isPublic && AreAllConstructorParamsOptional(src, firstParenIdx + 1, firstParenCloseIdx))
                    {
                        hasPublicParameterlessConstructor = true;
                    }
                }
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
            var isWritable = false;
            var isReadOnlyProp = false;
            if (firstParenIdx >= 0)
            {
                kind = ScriptMemberKind.Method;
            }
            else if (firstBraceIdx >= 0 || sawLambdaArrow)
            {
                kind = ScriptMemberKind.Property;
                if (firstBraceIdx >= 0 && bodyCloseIdx > firstBraceIdx)
                {
                    isWritable = HasAccessiblePropertySetter(src, firstBraceIdx + 1, bodyCloseIdx);
                }
                isReadOnlyProp = isPublic && !isStatic && !isWritable;
            }
            else
            {
                kind = ScriptMemberKind.Field;
            }

            string? defaultExpr = null;
            if (assignPos >= 0 && assignPos + 1 < declEnd)
            {
                var rawDef = src.Substring(assignPos + 1, declEnd - assignPos - 1).Trim().TrimEnd(';').Trim();
                if (rawDef.Length > 0 && rawDef.Length <= 80) defaultExpr = rawDef;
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
                EndOffset: declEnd,
                IsPublic: isPublic,
                IsStatic: isStatic,
                IsWritable: isWritable,
                IsReadOnlyProperty: isReadOnlyProp,
                DefaultExpression: defaultExpr,
                SourceUri: uri));
        }
    }

    private static bool AreAllConstructorParamsOptional(string src, int start, int end)
    {
        if (end <= start) return true;
        var pos = start;
        SkipCSharpTrivia(src, ref pos, end);
        if (pos >= end) return true;

        var segStart = pos;
        var depth = 0;
        var angle = 0;
        while (pos <= end)
        {
            var atEnd = pos == end;
            var c = atEnd ? ',' : src[pos];
            if (!atEnd && TrySkipCSharpStringOrChar(src, ref pos, end)) continue;
            if (!atEnd && c is '(' or '[' or '{') depth++;
            else if (!atEnd && c is ')' or ']' or '}' && depth > 0) depth--;
            else if (!atEnd && c == '<') angle++;
            else if (!atEnd && c == '>' && angle > 0) angle--;
            else if (atEnd || (c == ',' && depth == 0 && angle == 0))
            {
                var seg = src.Substring(segStart, pos - segStart).Trim();
                if (seg.Length > 0 && !seg.Contains('=', StringComparison.Ordinal) && !seg.StartsWith("params ", StringComparison.Ordinal))
                {
                    return false;
                }
                segStart = pos + 1;
            }
            pos++;
        }
        return true;
    }

    private static bool HasAccessiblePropertySetter(string src, int bodyStart, int bodyEnd)
    {
        var pos = bodyStart;
        var prevModifier = string.Empty;
        while (pos < bodyEnd)
        {
            SkipCSharpTrivia(src, ref pos, bodyEnd);
            if (pos >= bodyEnd) break;
            var c = src[pos];
            if (TrySkipCSharpStringOrChar(src, ref pos, bodyEnd)) continue;
            if (c == '[')
            {
                SkipBalanced(src, ref pos, bodyEnd, '[', ']');
                continue;
            }
            if (c == '{')
            {
                SkipBalanced(src, ref pos, bodyEnd, '{', '}');
                prevModifier = string.Empty;
                continue;
            }
            if (c == '=' && pos + 1 < bodyEnd && src[pos + 1] == '>')
            {
                // Skip expression-bodied accessor until ';'
                pos += 2;
                while (pos < bodyEnd && src[pos] != ';')
                {
                    if (TrySkipCSharpStringOrChar(src, ref pos, bodyEnd)) continue;
                    if (src[pos] == '{') { SkipBalanced(src, ref pos, bodyEnd, '{', '}'); continue; }
                    pos++;
                }
                if (pos < bodyEnd && src[pos] == ';') pos++;
                prevModifier = string.Empty;
                continue;
            }
            if (c == ';')
            {
                prevModifier = string.Empty;
                pos++;
                continue;
            }
            if (IsIdentStart(c))
            {
                var wStart = pos;
                while (pos < bodyEnd && IsIdentPart(src[pos])) pos++;
                var word = src.Substring(wStart, pos - wStart);
                if (word is "private" or "protected" or "internal")
                {
                    prevModifier = word;
                    continue;
                }
                if (word is "set" or "init")
                {
                    return string.IsNullOrEmpty(prevModifier);
                }
                if (word == "get")
                {
                    prevModifier = string.Empty;
                }
                continue;
            }
            pos++;
        }
        return false;
    }

    private static void ScanCSharpBodyForSlots(
        string uri,
        IncrementalTextBuffer buffer,
        string src,
        int start,
        int end,
        List<IndexedSlot> slots,
        out bool hasDefaultSlot,
        out bool hasDynamicSlots)
    {
        hasDefaultSlot = false;
        hasDynamicSlots = false;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pos = start;

        while (pos < end)
        {
            SkipCSharpTrivia(src, ref pos, end);
            if (pos >= end) break;
            if (TrySkipCSharpStringOrChar(src, ref pos, end)) continue;

            if (IsIdentStart(src[pos]))
            {
                var wStart = pos;
                while (pos < end && IsIdentPart(src[pos])) pos++;
                var word = src.Substring(wStart, pos - wStart);

                if (word == "DefaultSlot")
                {
                    hasDefaultSlot = true;
                    continue;
                }

                var isSlotCall = word is "GetSlot" or "HasSlot" or "MountSlot";
                if (!isSlotCall && word == "Slot" && wStart >= 1 && src[wStart - 1] == '.')
                {
                    isSlotCall = true;
                }

                if (isSlotCall)
                {
                    var look = pos;
                    SkipCSharpTrivia(src, ref look, end);
                    if (look < end && src[look] == '(')
                    {
                        var argStart = look + 1;
                        SkipCSharpTrivia(src, ref argStart, end);
                        if (argStart < end && src[argStart] == ')')
                        {
                            // Ui.Slot() -> default slot
                            hasDefaultSlot = true;
                            slots.Add(new IndexedSlot(null, buffer.GetRange(wStart, look - wStart + 2), uri));
                        }
                        else if (argStart < end && src[argStart] == '"')
                        {
                            var strEnd = argStart + 1;
                            while (strEnd < end && src[strEnd] != '"' && src[strEnd] != '\n')
                            {
                                if (src[strEnd] == '\\' && strEnd + 1 < end) { strEnd += 2; continue; }
                                strEnd++;
                            }
                            if (strEnd < end && src[strEnd] == '"')
                            {
                                var slotName = src.Substring(argStart + 1, strEnd - argStart - 1);
                                if (!string.IsNullOrWhiteSpace(slotName) && seen.Add(slotName))
                                {
                                    slots.Add(new IndexedSlot(slotName, buffer.GetRange(argStart + 1, strEnd - argStart - 1), uri));
                                }
                            }
                        }
                        else if (word is "GetSlot" or "HasSlot" or "MountSlot" or "Slot")
                        {
                            hasDynamicSlots = true;
                        }
                    }
                }
                continue;
            }

            pos++;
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
        string uri,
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
                    EndOffset: pos,
                    IsPublic: true,
                    IsStatic: true,
                    SourceUri: uri));
                while (pos < end && src[pos] != ',') pos++;
                if (pos < end) pos++;
                continue;
            }
            pos++;
        }
    }

    private static void ScanRecordPrimaryConstructorProps(
        string uri,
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
                    TryAddParamAsProperty(uri, buffer, src, segStart, pos, recordName, members);
                    break;
                }
            }
            else if (c == ',' && depth == 1)
            {
                TryAddParamAsProperty(uri, buffer, src, segStart, pos, recordName, members);
                segStart = pos + 1;
            }
            pos++;
        }
    }

    private static void TryAddParamAsProperty(
        string uri,
        IncrementalTextBuffer buffer,
        string src,
        int start,
        int end,
        string recordName,
        List<IndexedScriptMember> members)
    {
        var raw = src.Substring(start, Math.Max(0, end - start));
        string? defaultExpr = null;
        var eq = raw.IndexOf('=');
        if (eq >= 0)
        {
            defaultExpr = raw.Substring(eq + 1).Trim();
            raw = raw.Substring(0, eq);
        }
        raw = raw.Trim();
        var lastSpace = raw.LastIndexOfAny([' ', '\t', '\r', '\n']);
        if (lastSpace <= 0 || lastSpace + 1 >= raw.Length) return;
        var typeText = CollapseWhitespace(raw.Substring(0, lastSpace));
        var name = raw.Substring(lastSpace + 1).Trim();
        if (name.Length == 0 || !IsIdentStart(name[0])) return;
        var r = buffer.GetRange(start, Math.Max(1, end - start));
        var nameIdx = src.IndexOf(name, start, StringComparison.Ordinal);
        var nameRange = nameIdx >= start && nameIdx + name.Length <= end
            ? buffer.GetRange(nameIdx, name.Length)
            : r;
        members.Add(new IndexedScriptMember(
            name,
            ScriptMemberKind.Property,
            typeText,
            $"{typeText} {name} {{ get; init; }}",
            r,
            nameRange,
            OwnerTypeName: recordName,
            StartOffset: start,
            EndOffset: end,
            IsPublic: true,
            IsStatic: false,
            IsWritable: true,
            IsReadOnlyProperty: false,
            DefaultExpression: defaultExpr,
            SourceUri: uri));
    }

    // =========================================================================
    // Zero-reflection LESS @var & .mixin() scanner (inline + external .less)
    // =========================================================================

    internal static void ScanLessSymbolsInSlice(
        IncrementalTextBuffer buffer,
        int styleStart,
        int styleEnd,
        List<IndexedLessVariable> vars,
        List<IndexedLessMixin> mixins)
    {
        var src = buffer.Text;
        if (styleEnd <= styleStart || styleEnd > src.Length)
        {
            return;
        }

        var scopeStack = new Stack<int>();
        scopeStack.Push(styleStart);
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
                        else if (ch == ';' && braceDepth == 0 && parenDepth == 0) break;
                        else if (ch == '}' && braceDepth == 0 && parenDepth == 0) break;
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
            if (TrySkipCssUrl(src, start, ref pos, end)) continue;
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
            if (c == '{') stack.Push(pos);
            else if (c == '}' && stack.Count > 0) map[stack.Pop()] = pos;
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

    internal static void SkipCSharpTrivia(string src, ref int pos, int end)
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

    internal static bool TrySkipCSharpStringOrChar(string src, ref int pos, int end)
    {
        if (pos >= end) return false;
        var c = src[pos];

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

        var p = pos;
        var isVerbatim = false;
        while (p < end && (src[p] == '$' || src[p] == '@'))
        {
            if (src[p] == '@') isVerbatim = true;
            p++;
        }

        if (p >= end || src[p] != '"')
        {
            return false;
        }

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

        if (isVerbatim)
        {
            p++;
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

        p++;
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
