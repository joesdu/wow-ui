using System.Text.Json.Serialization;

namespace WowUI.DevTools.Protocol;

public sealed record RectDto(float X, float Y, float Width, float Height);
public sealed record InsetsDto(float Top, float Right, float Bottom, float Left);

public sealed record BoxModelDto(
    RectDto BorderBox,
    RectDto ContentBox,
    InsetsDto Margin,
    InsetsDto Border,
    InsetsDto Padding);

public sealed record ComputedStyleDto(
    string BackgroundHex,
    string BorderColorHex,
    string TextColorHex,
    float BorderRadius,
    float FontSize,
    float Opacity,
    float TranslateX,
    float TranslateY,
    uint ThemeHash);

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
    ElementNodeDto[] Children);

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
    float PaddingMD);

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
    long GpuTextureCacheEvictions = 0);

public sealed record DevToolsFullSnapshotDto(
    DateTimeOffset CapturedAtUtc,
    double AverageFps,
    ElementNodeDto? RootElement,
    ThemeTokenSnapshotDto Theme,
    MemoryTelemetryDto Memory,
    FrameTelemetryDto[] RecentFrames);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(DevToolsFullSnapshotDto))]
[JsonSerializable(typeof(ElementNodeDto))]
[JsonSerializable(typeof(ThemeTokenSnapshotDto))]
[JsonSerializable(typeof(MemoryTelemetryDto))]
[JsonSerializable(typeof(FrameTelemetryDto[]))]
public partial class DevToolsJsonContext : JsonSerializerContext;
