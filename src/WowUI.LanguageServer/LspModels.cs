using System.Text.Json;
using System.Text.Json.Serialization;

namespace WowUI.LanguageServer;

/// <summary>Zero-based UTF-16 line and character position per LSP 3.17.</summary>
public sealed record LspPosition(int Line, int Character);

/// <summary>Zero-based UTF-16 range per LSP 3.17.</summary>
public sealed record LspRange(LspPosition Start, LspPosition End);

/// <summary>Text edit applied to a document per LSP 3.17.</summary>
public sealed record LspTextEdit(LspRange Range, string NewText);

/// <summary>Workspace edit grouping document text edits by document URI per LSP 3.17.</summary>
public sealed record LspWorkspaceEdit(Dictionary<string, IReadOnlyList<LspTextEdit>> Changes);

/// <summary>Location inside a workspace document per LSP 3.17.</summary>
public sealed record LspLocation(string Uri, LspRange Range);

/// <summary>Diagnostic published via <c>textDocument/publishDiagnostics</c>.</summary>
public sealed record LspDiagnostic(LspRange Range, int Severity, string Code, string Source, string Message);

/// <summary>Completion item returned by <c>textDocument/completion</c>.</summary>
public sealed record LspCompletionItem(
    string Label,
    int Kind,
    string Detail,
    string? InsertText = null,
    string? Documentation = null,
    string? SortText = null,
    string? FilterText = null,
    IReadOnlyList<LspTextEdit>? AdditionalTextEdits = null);

/// <summary>Code action (Quick Fix / Refactor) returned by <c>textDocument/codeAction</c>.</summary>
public sealed record LspCodeAction(
    string Title,
    string Kind,
    LspWorkspaceEdit Edit,
    bool IsPreferred = false,
    IReadOnlyList<LspDiagnostic>? Diagnostics = null);

/// <summary>Single parameter descriptor inside <see cref="LspSignatureInformation"/>.</summary>
public sealed record LspParameterInformation(string Label, string? Documentation = null);

/// <summary>Callable overload signature returned inside <see cref="LspSignatureHelp"/>.</summary>
public sealed record LspSignatureInformation(
    string Label,
    string? Documentation = null,
    IReadOnlyList<LspParameterInformation>? Parameters = null);

/// <summary>Response payload for <c>textDocument/signatureHelp</c>.</summary>
public sealed record LspSignatureHelp(
    IReadOnlyList<LspSignatureInformation> Signatures,
    int ActiveSignature = 0,
    int ActiveParameter = 0);

/// <summary>Formatting options sent by <c>textDocument/formatting</c>, <c>rangeFormatting</c>, and <c>onTypeFormatting</c>.</summary>
public sealed record LspFormattingOptions(int TabSize = 4, bool InsertSpaces = true);

/// <summary>Document highlight item returned by <c>textDocument/documentHighlight</c> (Kind: 1=Text, 2=Read, 3=Write).</summary>
public sealed record LspDocumentHighlight(LspRange Range, int Kind = 1);

/// <summary>Folding range returned by <c>textDocument/foldingRange</c>.</summary>
public sealed record LspFoldingRange(int StartLine, int EndLine, string? Kind = null);

/// <summary>Prepare-rename response payload returned by <c>textDocument/prepareRename</c>.</summary>
public sealed record LspPrepareRenameResult(LspRange Range, string Placeholder);

/// <summary>Markdown hover payload returned by <see cref="WowUiLanguageService.GetHover"/>.</summary>
public sealed record LspHover(string Contents, LspRange? Range = null);

/// <summary>Hierarchical document symbol returned by <c>textDocument/documentSymbol</c>.</summary>
public sealed record LspDocumentSymbol(
    string Name,
    string? Detail,
    int Kind,
    LspRange Range,
    LspRange SelectionRange,
    IReadOnlyList<LspDocumentSymbol>? Children = null);

/// <summary>Single incremental or full content change from <c>textDocument/didChange</c>.</summary>
public sealed record LspTextDocumentContentChangeEvent(LspRange? Range, string Text);

/// <summary>Bidirectional UTF-16 source mapping entry between a <c>.wowui</c> (or imported stylesheet) file and its projected C# document.</summary>
public sealed record ProjectedSourceMapping(
    int SourceStartOffset,
    int SourceLength,
    LspRange SourceRange,
    int ProjectedStartOffset,
    int ProjectedLength,
    LspRange ProjectedRange,
    string Kind,
    string? SourceUri = null);

/// <summary>Response payload for the custom <c>wowui/projectedDocument</c> request and <c>wowui/projectedDocumentChanged</c> notification.</summary>
public sealed record ProjectedDocumentResult(
    string SourceUri,
    string ProjectedUri,
    int Version,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Code,
    IReadOnlyList<ProjectedSourceMapping> Mappings,
    bool IsFallback = false,
    bool HeaderIncomplete = false,
    string? ComponentFullName = null);

/// <summary>Response payload for the custom <c>wowui/mapPosition</c> bidirectional source-map request.</summary>
public sealed record LspPositionMapResult(string Uri, LspPosition Position, string Kind);

/// <summary>Reference search context from <c>textDocument/references</c>.</summary>
public sealed record LspReferenceContext(bool IncludeDeclaration = true);

/// <summary>Workspace file watcher change event from <c>workspace/didChangeWatchedFiles</c> (1=Created, 2=Changed, 3=Deleted).</summary>
public sealed record LspFileEvent(string Uri, int Type);

/// <summary>Notification batch entry emitted when a document or one of its cross-file dependencies changes.</summary>
public sealed record LspDocumentUpdate(
    string Uri,
    int? Version,
    IReadOnlyList<LspDiagnostic>? Diagnostics,
    ProjectedDocumentResult? ProjectedDocument = null);

internal sealed record LspMarkupContent(string Kind, string Value);

internal sealed record LspHoverWire(LspMarkupContent Contents, LspRange? Range = null);

internal sealed record LspPublishDiagnosticsParams(string Uri, int? Version, IReadOnlyList<LspDiagnostic> Diagnostics);

internal sealed record LspCompletionOptions(string[] TriggerCharacters);

internal sealed record LspSignatureHelpOptions(string[] TriggerCharacters);

internal sealed record LspDocumentOnTypeFormattingOptions(string FirstTriggerCharacter, string[] MoreTriggerCharacter);

internal sealed record LspRenameOptions(bool PrepareProvider);

internal sealed record LspSemanticTokensLegend(string[] TokenTypes, string[] TokenModifiers);

internal sealed record LspSemanticTokensOptions(LspSemanticTokensLegend Legend, bool Full);

/// <summary>Response payload for <c>textDocument/semanticTokens/full</c>.</summary>
public sealed record LspSemanticTokensResult(int[] Data);

internal sealed record LspServerCapabilities(
    int TextDocumentSync,
    bool HoverProvider,
    bool DefinitionProvider,
    bool ReferencesProvider,
    bool DocumentSymbolProvider,
    bool CodeActionProvider,
    bool DocumentFormattingProvider,
    bool DocumentRangeFormattingProvider,
    LspDocumentOnTypeFormattingOptions DocumentOnTypeFormattingProvider,
    bool DocumentHighlightProvider,
    bool FoldingRangeProvider,
    LspRenameOptions RenameProvider,
    LspCompletionOptions CompletionProvider,
    LspSignatureHelpOptions SignatureHelpProvider,
    LspSemanticTokensOptions SemanticTokensProvider);

internal sealed record LspServerInfo(string Name, string Version);

internal sealed record LspInitializeResult(LspServerCapabilities Capabilities, LspServerInfo ServerInfo);

internal static class LspCompletionItemKind
{
    public const int Text = 1;
    public const int Method = 2;
    public const int Function = 3;
    public const int Field = 5;
    public const int Variable = 6;
    public const int Class = 7;
    public const int Module = 9;
    public const int Property = 10;
    public const int Value = 12;
    public const int Enum = 13;
    public const int Keyword = 14;
    public const int Snippet = 15;
    public const int Color = 16;
    public const int File = 17;
    public const int Folder = 19;
    public const int EnumMember = 20;
    public const int Event = 23;
}

internal static class LspSymbolKind
{
    public const int Module = 2;
    public const int Namespace = 3;
    public const int Class = 5;
    public const int Method = 6;
    public const int Property = 7;
    public const int Field = 8;
    public const int Enum = 10;
    public const int Function = 12;
    public const int Variable = 13;
    public const int Constant = 14;
    public const int Struct = 23;
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(LspPosition))]
[JsonSerializable(typeof(LspRange))]
[JsonSerializable(typeof(LspTextEdit))]
[JsonSerializable(typeof(IReadOnlyList<LspTextEdit>))]
[JsonSerializable(typeof(LspWorkspaceEdit))]
[JsonSerializable(typeof(LspCodeAction))]
[JsonSerializable(typeof(IReadOnlyList<LspCodeAction>))]
[JsonSerializable(typeof(LspParameterInformation))]
[JsonSerializable(typeof(LspSignatureInformation))]
[JsonSerializable(typeof(LspSignatureHelp))]
[JsonSerializable(typeof(LspFormattingOptions))]
[JsonSerializable(typeof(LspDocumentHighlight))]
[JsonSerializable(typeof(IReadOnlyList<LspDocumentHighlight>))]
[JsonSerializable(typeof(LspFoldingRange))]
[JsonSerializable(typeof(IReadOnlyList<LspFoldingRange>))]
[JsonSerializable(typeof(LspPrepareRenameResult))]
[JsonSerializable(typeof(LspLocation))]
[JsonSerializable(typeof(IReadOnlyList<LspLocation>))]
[JsonSerializable(typeof(LspDiagnostic))]
[JsonSerializable(typeof(IReadOnlyList<LspDiagnostic>))]
[JsonSerializable(typeof(LspCompletionItem))]
[JsonSerializable(typeof(IReadOnlyList<LspCompletionItem>))]
[JsonSerializable(typeof(LspHover))]
[JsonSerializable(typeof(LspHoverWire))]
[JsonSerializable(typeof(LspMarkupContent))]
[JsonSerializable(typeof(LspDocumentSymbol))]
[JsonSerializable(typeof(IReadOnlyList<LspDocumentSymbol>))]
[JsonSerializable(typeof(LspPublishDiagnosticsParams))]
[JsonSerializable(typeof(LspInitializeResult))]
[JsonSerializable(typeof(LspSemanticTokensResult))]
[JsonSerializable(typeof(ProjectedSourceMapping))]
[JsonSerializable(typeof(IReadOnlyList<ProjectedSourceMapping>))]
[JsonSerializable(typeof(ProjectedDocumentResult))]
[JsonSerializable(typeof(LspPositionMapResult))]
[JsonSerializable(typeof(LspReferenceContext))]
[JsonSerializable(typeof(LspFileEvent))]
[JsonSerializable(typeof(IReadOnlyList<LspFileEvent>))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(JsonElement))]
internal sealed partial class LspJsonContext : JsonSerializerContext;
