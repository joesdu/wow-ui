using System.Text.Json.Serialization;

namespace WowUI.PreviewHost;

/// <summary>Theme, viewport, scenario, and inspection options for a preview session.</summary>
public sealed record PreviewOptions(
    string Theme = "light",
    string? PrimaryColor = null,
    int Width = 960,
    int Height = 640,
    float Scale = 1f,
    string? ScenarioId = null,
    bool InspectEnabled = false,
    string Mode = "auto");

/// <summary>Describes a discoverable preview scenario (default constructor, class <c>[WowPreview]</c>, or static factory).</summary>
public sealed record PreviewScenarioInfo(
    string Id,
    string Name,
    string Kind,
    int Width = 0,
    int Height = 0,
    string? Theme = null,
    string? PrimaryColor = null);

/// <summary>Compiler, parse, or runtime diagnostic surfaced in the preview diagnostics bar.</summary>
public sealed record PreviewDiagnostic(
    string Code,
    string Message,
    string Severity,
    string? FilePath = null,
    int Line = 1,
    int Column = 1);

/// <summary>Computed layout box model for an inspected or highlighted node (logical DIPs).</summary>
public sealed record PreviewBoxModel(
    uint NodeId,
    string Tag,
    string Classes,
    string? Text,
    float X,
    float Y,
    float Width,
    float Height,
    float ContentX,
    float ContentY,
    float ContentWidth,
    float ContentHeight,
    float PaddingTop,
    float PaddingRight,
    float PaddingBottom,
    float PaddingLeft,
    float BorderTop,
    float BorderRight,
    float BorderBottom,
    float BorderLeft);

/// <summary>1-based source location in a <c>.wowui</c> or companion file paired with its rendered box model.</summary>
public sealed record PreviewSourceLocation(
    string FilePath,
    int Line,
    int Column,
    int EndLine,
    int EndColumn,
    string ElementSummary,
    PreviewBoxModel? Box = null);

/// <summary>Initialize response returned by <c>preview/initialize</c>.</summary>
public sealed record PreviewInitializeResult(
    string Name,
    string Version,
    string Renderer,
    bool SupportsLiveMode,
    bool SupportsStaticFallback,
    bool SupportsHotPatch,
    bool SupportsInspect);

/// <summary>Request parameters for <c>preview/open</c>.</summary>
public sealed record PreviewOpenParams(
    string SessionId,
    string FilePath,
    string? Source = null,
    string? WorkspaceRoot = null,
    PreviewOptions? Options = null);

/// <summary>Request parameters for <c>preview/updateDocument</c> (live unsaved buffer updates).</summary>
public sealed record PreviewUpdateDocumentParams(
    string SessionId,
    string FilePath,
    string Source,
    bool TriggerRebuild = false);

/// <summary>Request parameters for <c>preview/setOptions</c>.</summary>
public sealed record PreviewSetOptionsParams(
    string SessionId,
    PreviewOptions Options);

/// <summary>Request parameters for <c>preview/pointerEvent</c>.</summary>
public sealed record PreviewPointerEventParams(
    string SessionId,
    string Kind,
    float X,
    float Y,
    float DeltaX = 0f,
    float DeltaY = 0f,
    int Button = 0);

/// <summary>Request parameters for <c>preview/keyEvent</c>.</summary>
public sealed record PreviewKeyEventParams(
    string SessionId,
    string Kind,
    string? Key = null,
    string? Text = null,
    bool Ctrl = false,
    bool Shift = false,
    bool Alt = false,
    bool Meta = false);

/// <summary>Request parameters for <c>preview/inspectAt</c>.</summary>
public sealed record PreviewInspectAtParams(
    string SessionId,
    float X,
    float Y,
    bool Reveal = false);

/// <summary>Request parameters for <c>preview/highlightSource</c> (editor cursor -> preview box highlight).</summary>
public sealed record PreviewHighlightSourceParams(
    string SessionId,
    string FilePath,
    int Line);

/// <summary>Request parameters for <c>preview/rebuild</c>.</summary>
public sealed record PreviewRebuildParams(
    string SessionId,
    bool ForceRebuild = true);

/// <summary>Request parameters for <c>preview/close</c>.</summary>
public sealed record PreviewCloseParams(string SessionId);

/// <summary>Result payload returned by <c>preview/inspectAt</c>.</summary>
public sealed record PreviewInspectResult(
    bool Hit,
    PreviewBoxModel? Box = null,
    PreviewSourceLocation? Source = null);

/// <summary>Frame notification (<c>preview/frame</c>) pushed whenever a session renders a new frame.</summary>
public sealed record PreviewFrameNotification(
    string SessionId,
    string FilePath,
    long FrameSequence,
    string Mode,
    string StatusMessage,
    string PngBase64,
    int LogicalWidth,
    int LogicalHeight,
    int PhysicalWidth,
    int PhysicalHeight,
    float Scale,
    double RenderMs,
    int NodeCount,
    string ComponentName,
    string Cursor,
    string Theme,
    string? PrimaryColor,
    IReadOnlyList<PreviewScenarioInfo> Scenarios,
    string ActiveScenarioId,
    IReadOnlyList<PreviewDiagnostic> Diagnostics,
    PreviewSourceLocation? InspectHighlight = null);

/// <summary>Transient status notification (<c>preview/status</c>) pushed during background builds or mode changes.</summary>
public sealed record PreviewStatusNotification(
    string SessionId,
    string FilePath,
    string State,
    string Message);

/// <summary>Notification (<c>preview/revealSource</c>) instructing the IDE to jump to a <c>.wowui</c> source location.</summary>
public sealed record PreviewRevealSourceNotification(
    string SessionId,
    PreviewSourceLocation Location);

/// <summary>Simple acknowledgment result returned by mutating preview requests.</summary>
public sealed record PreviewAckResult(bool Ok, string? Message = null);

/// <summary>Source-generated JSON serializer context for preview host protocol DTOs.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false)]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(PreviewOptions))]
[JsonSerializable(typeof(PreviewScenarioInfo))]
[JsonSerializable(typeof(PreviewDiagnostic))]
[JsonSerializable(typeof(PreviewBoxModel))]
[JsonSerializable(typeof(PreviewSourceLocation))]
[JsonSerializable(typeof(PreviewInitializeResult))]
[JsonSerializable(typeof(PreviewOpenParams))]
[JsonSerializable(typeof(PreviewUpdateDocumentParams))]
[JsonSerializable(typeof(PreviewSetOptionsParams))]
[JsonSerializable(typeof(PreviewPointerEventParams))]
[JsonSerializable(typeof(PreviewKeyEventParams))]
[JsonSerializable(typeof(PreviewInspectAtParams))]
[JsonSerializable(typeof(PreviewHighlightSourceParams))]
[JsonSerializable(typeof(PreviewRebuildParams))]
[JsonSerializable(typeof(PreviewCloseParams))]
[JsonSerializable(typeof(PreviewInspectResult))]
[JsonSerializable(typeof(PreviewFrameNotification))]
[JsonSerializable(typeof(PreviewStatusNotification))]
[JsonSerializable(typeof(PreviewRevealSourceNotification))]
[JsonSerializable(typeof(PreviewAckResult))]
internal sealed partial class PreviewJsonContext : JsonSerializerContext;
