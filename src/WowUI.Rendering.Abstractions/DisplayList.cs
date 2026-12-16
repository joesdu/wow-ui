using WowUI.Core;
using WowUI.Layout;

namespace WowUI.Rendering.Abstractions;

public enum DisplayListCommandKind : byte
{
    DrawRect = 1,
    DrawRRect = 2,
    DrawBorderRRect = 3,
    DrawText = 4,
    PushClipRect = 5,
    PopClip = 6,
    PushTransform = 7,
    PopTransform = 8,
    DrawLayer = 9
}

/// <summary>
/// Platform-agnostic GPU draw command IR shared by NImpeller (5 native platforms) and WebGPU/WebGL2 (WASM).
/// </summary>
public readonly record struct DisplayListCommand(
    DisplayListCommandKind Kind,
    LayoutRect Rect,
    uint ColorRgba,
    float Radius = 0f,
    float StrokeWidth = 0f,
    float FontSize = 14f,
    string? Text = null,
    uint LayerId = 0,
    uint LayerVersion = 0,
    float Opacity = 1f,
    TextParagraphStyle? TextStyle = null);

public sealed class DisplayList
{
    private readonly List<DisplayListCommand> _commands = new(64);
    private readonly Dictionary<uint, DisplayList> _layers = new();
    private readonly List<uint> _retiredLayerIds = new();

    public uint ClearColorRgba { get; set; } = 0xFFF5F5F5u;
    public IReadOnlyList<DisplayListCommand> Commands => _commands;
    public int CommandCount => _commands.Count;
    public int RegisteredLayerCount => _layers.Count;
    public IReadOnlyList<uint> RetiredLayerIds => _retiredLayerIds;

    public void Clear()
    {
        _commands.Clear();
        _layers.Clear();
        _retiredLayerIds.Clear();
    }

    public void RegisterLayer(uint layerId, DisplayList layer) => _layers[layerId] = layer;
    public bool TryGetLayer(uint layerId, out DisplayList? layer) => _layers.TryGetValue(layerId, out layer);
    public void RetireLayer(uint layerId) => _retiredLayerIds.Add(layerId);

    public void DrawRect(LayoutRect rect, uint colorRgba) => _commands.Add(new(DisplayListCommandKind.DrawRect, rect, colorRgba));
    public void DrawRRect(LayoutRect rect, float radius, uint colorRgba) => _commands.Add(new(DisplayListCommandKind.DrawRRect, rect, colorRgba, radius));
    public void DrawBorderRRect(LayoutRect rect, float radius, float strokeWidth, uint colorRgba) => _commands.Add(new(DisplayListCommandKind.DrawBorderRRect, rect, colorRgba, radius, strokeWidth));
    public void DrawText(LayoutRect rect, string text, float fontSize, uint colorRgba)
        => _commands.Add(new(DisplayListCommandKind.DrawText, rect, colorRgba, 0f, 0f, fontSize, text));
    public void DrawText(LayoutRect rect, string text, float fontSize, uint colorRgba, TextParagraphStyle? style)
        => _commands.Add(new(DisplayListCommandKind.DrawText, rect, colorRgba, 0f, 0f, fontSize, text, TextStyle: style));
    public void DrawRichText(LayoutRect rect, IReadOnlyList<TextSpanRun> spans, float defaultFontSize, uint defaultColorRgba, TextParagraphStyle? style = null)
    {
        var effectiveStyle = style is null
            ? new TextParagraphStyle { Spans = spans }
            : style.WithSpans(spans);
        var plainText = TextParagraphStyle.ConcatenateSpans(spans);
        _commands.Add(new(DisplayListCommandKind.DrawText, rect, defaultColorRgba, 0f, 0f, defaultFontSize, plainText, TextStyle: effectiveStyle));
    }
    public void PushTransform(float tx, float ty) => _commands.Add(new(DisplayListCommandKind.PushTransform, new LayoutRect(tx, ty, 0, 0), 0));
    public void PopTransform() => _commands.Add(new(DisplayListCommandKind.PopTransform, default, 0));
    public void DrawLayer(LayoutRect rect, uint layerId, uint layerVersion, float opacity = 1f)
        => _commands.Add(new(DisplayListCommandKind.DrawLayer, rect, 0u, 0f, 0f, 14f, null, layerId, layerVersion, opacity));
}

public readonly record struct GpuCacheStats(
    string BackendName,
    int CachedDisplayLists,
    int CachedParagraphs,
    int CachedTextures,
    long EstimatedGpuMemoryBytes,
    long DisplayListCacheHits = 0,
    long DisplayListCacheMisses = 0);

public interface IRenderBackend : IDisposable
{
    string BackendName { get; }
    RenderExecutionMode ExecutionMode { get; }
    void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor);
    GpuCacheStats GetCacheStats();

    /// <summary>Notifies the backend that the host surface's physical size or DPI scale changed (0x0 indicates minimized).</summary>
    void OnSurfaceChanged(int physicalWidth, int physicalHeight, float scaleFactor) { }

    /// <summary>Optional backend-provided text measurer (e.g. NImpeller Paragraph metrics); null falls back to headless estimation.</summary>
    ITextMeasurer? TextMeasurer => null;

    /// <summary>Optional backend-provided rich text measurer supporting multi-style spans, ellipsis, maxLines, and baseline metrics.</summary>
    IRichTextMeasurer? RichTextMeasurer => null;
}

/// <summary>Zero-allocation per-frame telemetry struct feeding F12 DevTools Performance Profiler.</summary>
public readonly record struct FrameMetrics(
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
    long ManagedAllocatedBytesDelta,
    bool Skipped = false);

/// <summary>Fixed-size ring buffer storing recent frame metrics with zero heap allocation during rendering.</summary>
public sealed class FrameMetricsRingBuffer
{
    private readonly FrameMetrics[] _buffer;
    private int _writeIndex;
    private int _count;

    public FrameMetricsRingBuffer(int capacity = 240)
    {
        _buffer = new FrameMetrics[Math.Max(16, capacity)];
    }

    public int Count => _count;

    public void Push(in FrameMetrics metrics)
    {
        _buffer[_writeIndex] = metrics;
        _writeIndex = (_writeIndex + 1) % _buffer.Length;
        if (_count < _buffer.Length) _count++;
    }

    public FrameMetrics[] Snapshot()
    {
        var result = new FrameMetrics[_count];
        var start = _count < _buffer.Length ? 0 : _writeIndex;
        for (var i = 0; i < _count; i++)
        {
            result[i] = _buffer[(start + i) % _buffer.Length];
        }
        return result;
    }

    public double AverageFps()
    {
        if (_count == 0) return 0;
        double totalMs = 0;
        var start = _count < _buffer.Length ? 0 : _writeIndex;
        for (var i = 0; i < _count; i++)
        {
            totalMs += _buffer[(start + i) % _buffer.Length].TotalFrameMs;
        }
        var avgMs = totalMs / _count;
        return avgMs <= 0.0001 ? 120.0 : Math.Min(240.0, 1000.0 / avgMs);
    }
}
