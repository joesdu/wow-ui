using System.Text.Json.Serialization;

namespace WowUI.DevTools.Protocol;

/// <summary>Axis-aligned rectangle in logical pixels.</summary>
public sealed record RectDto(float X, float Y, float Width, float Height);

/// <summary>Four-edge CSS spacing insets in logical pixels.</summary>
public sealed record InsetsDto(float Top, float Right, float Bottom, float Left);

/// <summary>Computed CSS box model for an inspected element node.</summary>
public sealed record BoxModelDto(
    RectDto BorderBox,
    RectDto ContentBox,
    InsetsDto Margin,
    InsetsDto Border,
    InsetsDto Padding);

/// <summary>Single active or toggled-off CSS style override displayed in DevTools (<c>element.style</c> or matched rules).</summary>
public sealed record StyleOverrideDto(string Property, string Value, bool Enabled = true);

/// <summary>Single <c>data-*</c> HTML-like attribute stored on an inspected element node.</summary>
public sealed record AttributeDto(string Name, string Value);

/// <summary>Single matched stylesheet rule with source origin, live-edit addressing, and cascade override diagnostics.</summary>
public sealed record StyleRuleMatchDto(
    string Selector,
    string? SourceFile,
    int SourceLine,
    int SourceOrder,
    bool IsScoped,
    string[] Declarations,
    string[]? OverriddenProperties = null,
    ushort ScopeId = 0,
    int SheetIndex = -1,
    int RuleIndex = -1,
    StyleOverrideDto[]? DisabledDeclarations = null,
    bool IsModified = false);

/// <summary>Computed visual and layout style summary for an inspected element node.</summary>
public sealed record ComputedStyleDto(
    string BackgroundHex,
    string BorderColorHex,
    string TextColorHex,
    float BorderRadius,
    float FontSize,
    float Opacity,
    float TranslateX,
    float TranslateY,
    uint ThemeHash,
    float BorderWidth = 0f,
    float Gap = 0f,
    string FlexDirection = "column",
    int FontWeight = 400,
    float ScaleX = 1f,
    float ScaleY = 1f,
    float RotationDeg = 0f,
    string Display = "flex",
    string Position = "static",
    string JustifyContent = "flex-start",
    string AlignItems = "stretch",
    string FlexWrap = "nowrap",
    float FlexGrow = 0f,
    float FlexShrink = 1f,
    string OverflowX = "visible",
    string OverflowY = "visible",
    float LineHeight = 1.5f,
    string? FontFamily = null,
    int? ZIndex = null,
    string? BoxShadow = null);

/// <summary>Serialized retained-tree element node for DevTools inspection.</summary>
public sealed record ElementNodeDto(
    uint NodeId,
    string Tag,
    string Name,
    string? Text,
    string[] Classes,
    string StateFlags,
    string BoundaryFlags,
    BoxModelDto BoxModel,
    ComputedStyleDto ComputedStyle,
    ElementNodeDto[] Children,
    StyleOverrideDto[]? InlineOverrides = null,
    StyleRuleMatchDto[]? MatchedRules = null,
    AttributeDto[]? Attributes = null,
    bool IsHidden = false);

/// <summary>Active resolved Design Token theme snapshot.</summary>
public sealed record ThemeTokenSnapshotDto(
    uint ThemeHash,
    string[] Algorithms,
    bool IsDark,
    bool IsCompact,
    string ColorPrimary,
    string ColorBgContainer,
    string ColorBgLayout,
    string ColorText,
    string ColorBorder,
    float BorderRadius,
    float ControlHeight,
    float PaddingMD,
    bool Motion = true);

/// <summary>Per-frame 6-stage pipeline timing and allocation telemetry.</summary>
public sealed record FrameTelemetryDto(
    long FrameNumber,
    double TotalFrameMs,
    double InputMs,
    double ReactiveFlushMs,
    double StyleMs,
    double LayoutMs,
    double PaintRecordMs,
    double GpuSubmitMs,
    int ActiveNodes,
    int NodesLaidOut,
    int DrawCommands,
    long ManagedAllocatedBytesDelta);

/// <summary>
/// Runtime memory, GC, NodeArena, style cache, and GPU cache telemetry snapshot.
/// <paramref name="GpuTextureMemoryBytes"/> tracks exact RGBA8888 bytes of LRU-cached GPU textures
/// (excluding uncached transient oversized uploads or retired handles still retained by an in-flight display list).
/// </summary>
public sealed record MemoryTelemetryDto(
    long ManagedHeapBytes,
    int Gen0Collections,
    int Gen1Collections,
    int Gen2Collections,
    long TotalAllocatedBytes,
    int ArenaActiveNodes,
    int ArenaCapacity,
    int ArenaFreeSlots,
    int CachedStyleSheets,
    long StyleCacheHits,
    long StyleCacheMisses,
    int ActiveReactiveEffects,
    long TotalReactiveNotifications,
    string GpuBackendName,
    int GpuCachedDisplayLists,
    int GpuCachedParagraphs,
    long EstimatedGpuMemoryBytes,
    int RepaintBoundaryCount = 0,
    long RepaintBoundaryCacheHits = 0,
    long RepaintBoundaryCacheMisses = 0,
    double RepaintBoundaryHitRate = 0.0,
    long GpuDisplayListCacheHits = 0,
    long GpuDisplayListCacheMisses = 0,
    int GpuCachedTextures = 0,
    long GpuTextureMemoryBytes = 0,
    long GpuTextureCacheMaxBytes = 0,
    long GpuTextureCacheHits = 0,
    long GpuTextureCacheMisses = 0,
    long GpuTextureCacheEvictions = 0,
    long ProcessWorkingSetBytes = 0,
    int GcMemoryLoadPercent = 0);

/// <summary>Single time-series sample for DevTools Memory, GC, Arena, and GPU texture trend charts.</summary>
public sealed record MemorySampleDto(
    DateTimeOffset TimestampUtc,
    long ManagedHeapBytes,
    int Gen0Collections,
    int Gen1Collections,
    int Gen2Collections,
    int ArenaActiveNodes,
    long GpuTextureMemoryBytes,
    long EstimatedGpuMemoryBytes);

/// <summary>Complete DevTools telemetry and element-tree snapshot pushed over HTTP or WebSocket.</summary>
public sealed record DevToolsFullSnapshotDto(
    DateTimeOffset CapturedAtUtc,
    double AverageFps,
    ElementNodeDto? RootElement,
    ThemeTokenSnapshotDto Theme,
    MemoryTelemetryDto Memory,
    FrameTelemetryDto[] RecentFrames,
    MemorySampleDto[]? MemoryTrend = null,
    uint SelectedNodeId = 0,
    bool ShowLayoutBounds = false,
    bool ShowRepaintBoundaries = false,
    bool PickerMode = false,
    uint HoveredNodeId = 0,
    float ViewportWidth = 0f,
    float ViewportHeight = 0f,
    bool CanUndo = false,
    bool CanRedo = false,
    string? LastUndoLabel = null,
    string? LastRedoLabel = null);

/// <summary>
/// Interactive DevTools command sent from a remote client over WebSocket (<c>/ws</c>) or HTTP (<c>POST /api/command</c>).
/// Supported commands: <c>selectNode</c>, <c>hoverNode</c>, <c>hoverAt</c>, <c>pickAt</c>, <c>setPickerMode</c>,
/// <c>setInlineStyle</c>, <c>applyCssText</c>, <c>toggleInlineProperty</c>, <c>removeInlineProperty</c>, <c>clearInlineStyle</c>,
/// <c>setRuleStyle</c>, <c>toggleRuleProperty</c>, <c>removeRuleProperty</c>, <c>resetRuleStyle</c>,
/// <c>toggleState</c>, <c>toggleClass</c>, <c>setText</c>, <c>setName</c>, <c>setAttribute</c>, <c>removeAttribute</c>,
/// <c>toggleHidden</c>, <c>insertElement</c>, <c>duplicateNode</c>, <c>deleteNode</c>, <c>moveNode</c>,
/// <c>exportCss</c>, <c>undo</c>, <c>redo</c>, <c>updateTheme</c>, <c>setOverlayFlags</c>, <c>forceGc</c>, and <c>getSnapshot</c>.
/// </summary>
public sealed record DevToolsCommandDto(
    string Command,
    string? RequestId = null,
    uint? NodeId = null,
    float? X = null,
    float? Y = null,
    string? Property = null,
    string? Value = null,
    string? Preset = null,
    string? PrimaryHex = null,
    bool? Motion = null,
    bool? ShowLayoutBounds = null,
    bool? ShowRepaintBoundaries = null,
    bool? ClearSelection = null,
    string? StateName = null,
    string? ClassName = null,
    bool? Enabled = null,
    string? Text = null,
    bool? PickerMode = null,
    string? AttributeName = null,
    string? AttributeValue = null,
    string? Tag = null,
    string? Name = null,
    string? PositionMode = null,
    ushort? ScopeId = null,
    int? SheetIndex = null,
    int? RuleIndex = null,
    string? CssText = null);

/// <summary>Execution result returned for a <see cref="DevToolsCommandDto"/>.</summary>
public sealed record DevToolsCommandResultDto(
    bool Success,
    string Command,
    string? Message = null,
    string? RequestId = null,
    uint? SelectedNodeId = null,
    uint? CreatedNodeId = null,
    string? ExportedCss = null);

/// <summary>
/// Typed WebSocket message envelope pushed by <c>DevToolsRemoteServer</c> (<c>Type</c> is <c>"snapshot"</c> or <c>"commandResult"</c>).
/// </summary>
public sealed record DevToolsWsMessageDto(
    string Type,
    DevToolsFullSnapshotDto? Snapshot = null,
    DevToolsCommandResultDto? Result = null);

[JsonSourceGenerationOptions(
    GenerationMode = JsonSourceGenerationMode.Metadata,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    WriteIndented = true)]
[JsonSerializable(typeof(DevToolsFullSnapshotDto))]
[JsonSerializable(typeof(ElementNodeDto))]
[JsonSerializable(typeof(StyleOverrideDto))]
[JsonSerializable(typeof(StyleOverrideDto[]))]
[JsonSerializable(typeof(AttributeDto))]
[JsonSerializable(typeof(AttributeDto[]))]
[JsonSerializable(typeof(StyleRuleMatchDto))]
[JsonSerializable(typeof(StyleRuleMatchDto[]))]
[JsonSerializable(typeof(ThemeTokenSnapshotDto))]
[JsonSerializable(typeof(MemoryTelemetryDto))]
[JsonSerializable(typeof(MemorySampleDto))]
[JsonSerializable(typeof(MemorySampleDto[]))]
[JsonSerializable(typeof(FrameTelemetryDto[]))]
[JsonSerializable(typeof(DevToolsCommandDto))]
[JsonSerializable(typeof(DevToolsCommandResultDto))]
[JsonSerializable(typeof(DevToolsWsMessageDto))]
public partial class DevToolsJsonContext : JsonSerializerContext;
