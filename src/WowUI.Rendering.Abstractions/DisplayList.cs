using System.Numerics;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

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
    DrawLayer = 9,
    PushClipRRect = 10,
    PushSaveLayer = 11,
    PopSaveLayer = 12,
    PushTransformMatrix = 13,
    DrawBoxShadow = 14,
    DrawLinearGradientRRect = 15,
    DrawRadialGradientRRect = 16,
    DrawImage = 17,
    DrawPath = 18,
    DrawLine = 19
}

/// <summary>Boolean clipping combination mode shared by NImpeller and WebGPU/WebGL2 backends.</summary>
public enum ClipOperation : byte
{
    Intersect = 0,
    Difference = 1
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
    TextParagraphStyle? TextStyle = null,
    Matrix3x2 Transform = default,
    ClipOperation ClipOp = ClipOperation.Intersect,
    BoxShadowEffect BoxShadow = default,
    GradientBrush? Gradient = null,
    ImageKey ImageKey = default,
    uint ImageVersion = 0,
    ImageFit ImageFit = ImageFit.Contain,
    ImageSampling ImageSampling = ImageSampling.Linear,
    DecodedImage? Image = null,
    VectorPathLayer VectorPath = default,
    CssBorderStyle BorderStyle = CssBorderStyle.Solid,
    CornerRadii CornerRadii = default);

public sealed class DisplayList
{
    private readonly List<DisplayListCommand> _commands = new(64);
    private readonly Dictionary<uint, DisplayList> _layers = new();
    private readonly Stack<DisplayList> _recycledLayers = new();
    private readonly List<uint> _retiredLayerIds = new();
    private bool _ownsLayerCopies;

    public uint ClearColorRgba { get; set; } = 0xFFF5F5F5u;
    /// <summary>Optional thread-safe image source registry consulted when resolving key-only <c>DrawImage</c> commands.</summary>
    public ImageSourceRegistry? ImageRegistry { get; set; }
    public IReadOnlyList<DisplayListCommand> Commands => _commands;
    public int CommandCount => _commands.Count;
    public int RegisteredLayerCount => _layers.Count;
    public IReadOnlyList<uint> RetiredLayerIds => _retiredLayerIds;

    public void Clear()
    {
        _commands.Clear();
        if (_layers.Count > 0)
        {
            if (_ownsLayerCopies)
            {
                foreach (var layer in _layers.Values)
                {
                    layer.Clear();
                    if (_recycledLayers.Count < 32)
                    {
                        _recycledLayers.Push(layer);
                    }
                }
            }
            _layers.Clear();
        }
        _ownsLayerCopies = false;
        _retiredLayerIds.Clear();
        ImageRegistry = null;
    }

    /// <summary>Releases idle recycled sub-layer buffers and trims oversized command storage when memory is reclaimed.</summary>
    public void TrimExcess()
    {
        _recycledLayers.Clear();
        if (_commands.Count == 0 && _commands.Capacity > 128)
        {
            _commands.Capacity = 64;
        }
        else
        {
            _commands.TrimExcess();
        }
        if (_retiredLayerIds.Count == 0 && _retiredLayerIds.Capacity > 32)
        {
            _retiredLayerIds.Capacity = 8;
        }
    }

    /// <summary>
    /// Copies all commands, retired layer IDs, and nested RepaintBoundary layers from <paramref name="source"/>
    /// into this buffer so the snapshot can be safely consumed on a dedicated Raster thread while the UI thread
    /// clears and records the next frame. Any unresolved key-only <c>DrawImage</c> commands (including inside nested
    /// layers) are frozen on the calling thread against <paramref name="source"/>'s <see cref="ImageRegistry"/>, and
    /// <see cref="ImageRegistry"/> is intentionally cleared on the snapshot so the Raster thread never reads a live registry.
    /// </summary>
    public void CopyFrom(DisplayList source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (ReferenceEquals(this, source)) return;

        CopyFromCore(source, inheritedRegistry: null);
    }

    private void CopyFromCore(DisplayList source, ImageSourceRegistry? inheritedRegistry)
    {
        Clear();
        ClearColorRgba = source.ClearColorRgba;

        var effectiveRegistry = source.ImageRegistry ?? inheritedRegistry;
        // Snapshot intentionally holds ImageRegistry = null so Raster replay strictly consumes frozen DecodedImage snapshots.

        var srcCommands = source._commands;
        if (_commands.Capacity < srcCommands.Count)
        {
            _commands.Capacity = srcCommands.Count;
        }
        for (var i = 0; i < srcCommands.Count; i++)
        {
            var cmd = srcCommands[i];
            if (cmd.TextStyle is not null)
            {
                var frozen = cmd.TextStyle.CreateImmutableSnapshot();
                if (!ReferenceEquals(frozen, cmd.TextStyle))
                {
                    cmd = cmd with { TextStyle = frozen };
                }
            }
            if (cmd.Gradient is not null)
            {
                var frozenGrad = cmd.Gradient.CreateImmutableSnapshot();
                if (!ReferenceEquals(frozenGrad, cmd.Gradient))
                {
                    cmd = cmd with { Gradient = frozenGrad };
                }
            }
            if (cmd.Kind == DisplayListCommandKind.DrawImage
                && cmd.Image is null
                && effectiveRegistry is not null
                && effectiveRegistry.TryGet(cmd.ImageKey, out var resolvedImg, out var resolvedVer)
                && resolvedImg is not null)
            {
                cmd = cmd with
                {
                    Image = resolvedImg,
                    ImageVersion = cmd.ImageVersion != 0u ? cmd.ImageVersion : resolvedVer
                };
            }
            _commands.Add(cmd);
        }

        var srcRetired = source._retiredLayerIds;
        if (_retiredLayerIds.Capacity < srcRetired.Count)
        {
            _retiredLayerIds.Capacity = srcRetired.Count;
        }
        for (var i = 0; i < srcRetired.Count; i++)
        {
            _retiredLayerIds.Add(srcRetired[i]);
        }

        if (source._layers.Count > 0)
        {
            _ownsLayerCopies = true;
            foreach (var kv in source._layers)
            {
                var layerCopy = _recycledLayers.Count > 0 ? _recycledLayers.Pop() : new DisplayList();
                layerCopy.CopyFromCore(kv.Value, effectiveRegistry);
                _layers[kv.Key] = layerCopy;
            }
        }
    }

    public void RegisterLayer(uint layerId, DisplayList layer) => _layers[layerId] = layer;
    public bool TryGetLayer(uint layerId, out DisplayList? layer) => _layers.TryGetValue(layerId, out layer);
    public void RetireLayer(uint layerId) => _retiredLayerIds.Add(layerId);

    public void DrawRect(LayoutRect rect, uint colorRgba) => _commands.Add(new(DisplayListCommandKind.DrawRect, rect, colorRgba));
    public void DrawRRect(LayoutRect rect, float radius, uint colorRgba) => _commands.Add(new(DisplayListCommandKind.DrawRRect, rect, colorRgba, radius));
    public void DrawRRect(LayoutRect rect, float radius, uint colorRgba, CornerRadii cornerRadii) => _commands.Add(new(DisplayListCommandKind.DrawRRect, rect, colorRgba, radius, CornerRadii: cornerRadii));
    public void DrawBorderRRect(LayoutRect rect, float radius, float strokeWidth, uint colorRgba, CssBorderStyle borderStyle = CssBorderStyle.Solid, CornerRadii cornerRadii = default)
        => _commands.Add(new(DisplayListCommandKind.DrawBorderRRect, rect, colorRgba, radius, strokeWidth, BorderStyle: borderStyle, CornerRadii: cornerRadii));
    public void DrawLine(float x1, float y1, float x2, float y2, float strokeWidth, uint colorRgba, CssBorderStyle borderStyle = CssBorderStyle.Solid)
        => _commands.Add(new(DisplayListCommandKind.DrawLine, new LayoutRect(x1, y1, x2 - x1, y2 - y1), colorRgba, 0f, strokeWidth, BorderStyle: borderStyle));
    public void DrawText(LayoutRect rect, string text, float fontSize, uint colorRgba)
        => _commands.Add(new(DisplayListCommandKind.DrawText, rect, colorRgba, 0f, 0f, fontSize, text));
    public void DrawText(LayoutRect rect, string text, float fontSize, uint colorRgba, TextParagraphStyle? style)
        => _commands.Add(new(DisplayListCommandKind.DrawText, rect, colorRgba, 0f, 0f, fontSize, text, TextStyle: style?.CreateImmutableSnapshot()));
    public void DrawRichText(LayoutRect rect, IReadOnlyList<TextSpanRun> spans, float defaultFontSize, uint defaultColorRgba, TextParagraphStyle? style = null)
    {
        var effectiveStyle = (style is null
            ? new TextParagraphStyle { Spans = spans }
            : style.WithSpans(spans)).CreateImmutableSnapshot();
        var plainText = TextParagraphStyle.ConcatenateSpans(effectiveStyle.Spans!);
        _commands.Add(new(DisplayListCommandKind.DrawText, rect, defaultColorRgba, 0f, 0f, defaultFontSize, plainText, TextStyle: effectiveStyle));
    }
    public void PushClipRect(LayoutRect rect, ClipOperation op = ClipOperation.Intersect)
        => _commands.Add(new(DisplayListCommandKind.PushClipRect, rect, 0u, ClipOp: op));
    public void PushClipRRect(LayoutRect rect, float radius, ClipOperation op = ClipOperation.Intersect)
        => _commands.Add(new(DisplayListCommandKind.PushClipRRect, rect, 0u, Radius: MathF.Max(0f, radius), ClipOp: op));
    public void PopClip()
        => _commands.Add(new(DisplayListCommandKind.PopClip, default, 0u));
    public void PushSaveLayer(LayoutRect bounds, float opacity)
        => _commands.Add(new(DisplayListCommandKind.PushSaveLayer, bounds, 0u, Opacity: Math.Clamp(opacity, 0f, 1f)));
    public void PopSaveLayer()
        => _commands.Add(new(DisplayListCommandKind.PopSaveLayer, default, 0u));
    public void PushTransform(float tx, float ty)
        => _commands.Add(new(DisplayListCommandKind.PushTransform, new LayoutRect(tx, ty, 0, 0), 0u, Transform: Matrix3x2.CreateTranslation(tx, ty)));
    public void PushTransform(Matrix3x2 matrix)
        => _commands.Add(new(DisplayListCommandKind.PushTransformMatrix, default, 0u, Transform: matrix));
    public void PopTransform() => _commands.Add(new(DisplayListCommandKind.PopTransform, default, 0));
    public void DrawLayer(LayoutRect rect, uint layerId, uint layerVersion, float opacity = 1f)
        => _commands.Add(new(DisplayListCommandKind.DrawLayer, rect, 0u, 0f, 0f, 14f, null, layerId, layerVersion, Math.Clamp(opacity, 0f, 1f)));

    /// <summary>Records a single outer or inset <c>box-shadow</c> pass around/inside <paramref name="rect"/>.</summary>
    public void DrawBoxShadow(LayoutRect rect, float radius, in BoxShadowEffect shadow)
    {
        if (!shadow.IsVisible) return;
        _commands.Add(new(
            DisplayListCommandKind.DrawBoxShadow,
            rect,
            shadow.ColorRgba,
            Radius: MathF.Max(0f, radius),
            BoxShadow: shadow));
    }

    /// <summary>Records multiple <c>box-shadow</c> layers in W3C CSS back-to-front order (layer 0 painted on top).</summary>
    public void DrawBoxShadows(LayoutRect rect, float radius, ReadOnlySpan<BoxShadowEffect> shadows)
    {
        for (var i = shadows.Length - 1; i >= 0; i--)
        {
            DrawBoxShadow(rect, radius, in shadows[i]);
        }
    }

    /// <summary>Records all active layers of a <see cref="BoxShadowToken"/> in W3C CSS back-to-front order with zero heap allocation.</summary>
    public void DrawBoxShadows(LayoutRect rect, float radius, in BoxShadowToken token)
    {
        if (token.LayerCount == 0) return;
        Span<BoxShadowEffect> layers = stackalloc BoxShadowEffect[3];
        var count = BoxShadowEffect.CopyFromToken(in token, layers);
        DrawBoxShadows(rect, radius, layers[..count]);
    }

    /// <summary>Records a linear gradient rounded rectangle fill.</summary>
    public void DrawLinearGradientRRect(LayoutRect rect, float radius, LinearGradientBrush gradient)
    {
        ArgumentNullException.ThrowIfNull(gradient);
        _commands.Add(new(
            DisplayListCommandKind.DrawLinearGradientRRect,
            rect,
            0u,
            Radius: MathF.Max(0f, radius),
            Gradient: gradient.CreateImmutableSnapshot()));
    }

    /// <summary>Records a radial gradient rounded rectangle fill.</summary>
    public void DrawRadialGradientRRect(LayoutRect rect, float radius, RadialGradientBrush gradient)
    {
        ArgumentNullException.ThrowIfNull(gradient);
        _commands.Add(new(
            DisplayListCommandKind.DrawRadialGradientRRect,
            rect,
            0u,
            Radius: MathF.Max(0f, radius),
            Gradient: gradient.CreateImmutableSnapshot()));
    }

    /// <summary>Records either a linear or radial gradient rounded rectangle fill.</summary>
    public void DrawGradientRRect(LayoutRect rect, float radius, GradientBrush gradient)
    {
        ArgumentNullException.ThrowIfNull(gradient);
        switch (gradient)
        {
            case LinearGradientBrush lg:
                DrawLinearGradientRRect(rect, radius, lg);
                break;
            case RadialGradientBrush rg:
                DrawRadialGradientRRect(rect, radius, rg);
                break;
            default:
                throw new NotSupportedException($"Unsupported gradient brush type '{gradient.GetType().Name}'.");
        }
    }

    /// <summary>Records an immutable native vector path fill/stroke command scaled to <paramref name="rect"/>.</summary>
    public void DrawPath(LayoutRect rect, in VectorPathLayer layer)
    {
        if (layer.Path is null || layer.Path.VerbCount == 0) return;
        _commands.Add(new(
            DisplayListCommandKind.DrawPath,
            rect,
            layer.FillRgba,
            StrokeWidth: layer.StrokeWidth,
            Opacity: 1f,
            VectorPath: layer));
    }

    /// <summary>
    /// Records an image texture draw command carrying an immutable <see cref="DecodedImage"/> payload keyed by <paramref name="key"/>
    /// so Raster-thread GPU caches can upload, reuse, and seamlessly re-upload after LRU eviction.
    /// </summary>
    public void DrawImage(
        LayoutRect rect,
        ImageKey key,
        DecodedImage image,
        ImageFit fit = ImageFit.Contain,
        ImageSampling sampling = ImageSampling.Linear,
        float radius = 0f,
        float opacity = 1f,
        uint imageVersion = 1u)
    {
        ArgumentNullException.ThrowIfNull(image);
        _commands.Add(new(
            DisplayListCommandKind.DrawImage,
            rect,
            0u,
            Radius: MathF.Max(0f, radius),
            Opacity: Math.Clamp(opacity, 0f, 1f),
            ImageKey: key,
            ImageVersion: imageVersion,
            ImageFit: fit,
            ImageSampling: sampling,
            Image: image));
    }

    /// <summary>
    /// Records an image draw command by <see cref="ImageKey"/>, automatically attaching the current decoded bitmap and version
    /// from <see cref="ImageRegistry"/> when registered.
    /// </summary>
    public void DrawImage(
        LayoutRect rect,
        ImageKey key,
        ImageFit fit = ImageFit.Contain,
        ImageSampling sampling = ImageSampling.Linear,
        float radius = 0f,
        float opacity = 1f,
        uint imageVersion = 0u)
    {
        DecodedImage? resolved = null;
        var resolvedVersion = imageVersion;
        if (ImageRegistry is not null && ImageRegistry.TryGet(key, out var regImg, out var regVer))
        {
            resolved = regImg;
            if (resolvedVersion == 0u) resolvedVersion = regVer;
        }

        _commands.Add(new(
            DisplayListCommandKind.DrawImage,
            rect,
            0u,
            Radius: MathF.Max(0f, radius),
            Opacity: Math.Clamp(opacity, 0f, 1f),
            ImageKey: key,
            ImageVersion: resolvedVersion,
            ImageFit: fit,
            ImageSampling: sampling,
            Image: resolved));
    }
}

/// <summary>
/// GPU backend cache telemetry snapshot. <see cref="TextureCacheBytes"/> reports the exact RGBA8888 footprint
/// of textures currently owned by the LRU cache (excluding transient oversized uploads or retired handles still
/// retained internally by an in-flight native display list).
/// </summary>
public readonly record struct GpuCacheStats(
    string BackendName,
    int CachedDisplayLists,
    int CachedParagraphs,
    int CachedTextures,
    long EstimatedGpuMemoryBytes,
    long DisplayListCacheHits = 0,
    long DisplayListCacheMisses = 0,
    long TextureCacheBytes = 0,
    long TextureCacheMaxBytes = 0,
    long TextureCacheHits = 0,
    long TextureCacheMisses = 0,
    long TextureCacheEvictions = 0);

public interface IRenderBackend : IDisposable
{
    string BackendName { get; }
    RenderExecutionMode ExecutionMode { get; }
    void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor);
    GpuCacheStats GetCacheStats();

    /// <summary>Notifies the backend that the host surface's physical size or DPI scale changed (0x0 indicates minimized).</summary>
    void OnSurfaceChanged(int physicalWidth, int physicalHeight, float scaleFactor) { }

    /// <summary>
    /// Notifies the backend that the host surface's visible physical dimensions and optional oversized DirectComposition
    /// backing dimensions changed (<c>0x0</c> indicates minimized).
    /// </summary>
    void OnSurfaceChanged(int physicalWidth, int physicalHeight, float scaleFactor, int backingPhysicalWidth, int backingPhysicalHeight)
        => OnSurfaceChanged(physicalWidth, physicalHeight, scaleFactor);

    /// <summary>Detaches the active OS surface/swapchain while keeping the underlying GPU device, textures, and fonts alive.</summary>
    void DetachSurfaceKeepContext() { }

    /// <summary>Total frames submitted to this backend.</summary>
    int SubmittedFrames => 0;

    /// <summary>Total frames whose rasterization completed on this backend.</summary>
    int CompletedFrames => SubmittedFrames;

    /// <summary>Total frames presented to a live hardware/OS GPU surface (or <see cref="SubmittedFrames"/> in headless mode).</summary>
    int GpuPresentedFrames => CompletedFrames;

    /// <summary>True when an active native GPU device and surface are attached.</summary>
    bool IsNativeGpuActive => false;

    /// <summary>True when the attached surface is currently minimized (<c>0x0</c>).</summary>
    bool IsSurfaceMinimized => false;

    /// <summary>Current attached native surface physical width in pixels (<c>0</c> if unattached or headless).</summary>
    int SurfacePhysicalWidth => 0;

    /// <summary>Current attached native surface physical height in pixels (<c>0</c> if unattached or headless).</summary>
    int SurfacePhysicalHeight => 0;

    /// <summary>Current attached native surface DPI scale factor (<c>1.0</c> if unattached or headless).</summary>
    float SurfaceScaleFactor => 1f;

    /// <summary>Switches between <see cref="RenderExecutionMode.SingleThreaded"/> and <see cref="RenderExecutionMode.DualThreadPipelined"/> when supported.</summary>
    void SetExecutionMode(RenderExecutionMode mode) { }

    /// <summary>When true, minimizing the window (<c>0x0</c>) trims transient GPU/paragraph/layer caches automatically.</summary>
    bool TrimCachesOnMinimize
    {
        get => true;
        set { }
    }

    /// <summary>Configured maximum byte budget for the backend's GPU texture LRU cache (<c>0</c> if unbounded or unsupported).</summary>
    long MaxTextureCacheBytes => 0L;

    /// <summary>Updates the GPU texture LRU cache byte budget and evicts excess textures.</summary>
    void SetMaxTextureCacheBytes(long maxBytes) { }

    /// <summary>Configures swapchain presentation preference (<see langword="true"/> for uncapped/manual FPS, <see langword="false"/> for VSync).</summary>
    void SetPreferUncappedPresentMode(bool preferUncapped) { }

    /// <summary>Reclaims idle caches, transient GPU surfaces, and optionally cached display lists and GPU textures.</summary>
    void TrimMemory(bool clearDisplayListCaches = false, bool clearTextures = false) { }

    /// <summary>Blocks until all previously submitted pipelined frames have finished rasterizing and presenting (no-op for synchronous backends).</summary>
    void Flush() { }

    /// <summary>Optional backend-provided text measurer (e.g. NImpeller Paragraph metrics); null falls back to headless estimation.</summary>
    ITextMeasurer? TextMeasurer => null;

    /// <summary>Optional backend-provided rich text measurer supporting multi-style spans, ellipsis, maxLines, and baseline metrics.</summary>
    IRichTextMeasurer? RichTextMeasurer => null;

    /// <summary>Optional backend-provided caret and selection geometry measurer matching rendered paragraphs.</summary>
    ITextCaretMeasurer? CaretMeasurer => null;

    /// <summary>
    /// Registers raw font bytes (TTF/OTF/TTC) dynamically into the backend's font engine under <paramref name="familyAlias"/>
    /// (used by async web font loaders and runtime font registration without coupling to a specific rendering engine).
    /// </summary>
    bool RegisterFontBytes(
        string familyAlias,
        ReadOnlySpan<byte> fontBytes,
        int weight = 400,
        TextFontStyle style = TextFontStyle.Normal,
        FontScriptCoverage coverage = FontScriptCoverage.All)
        => false;

    /// <summary>Invalidates cached text metrics and shaped paragraphs after dynamic font registration.</summary>
    void InvalidateTextCaches() { }

    /// <summary>Optional diagnostic event raised right before a frame's <see cref="DisplayList"/> is compiled or rasterized.</summary>
    event Action<DisplayList>? RasterFrameExecuting
    {
        add { }
        remove { }
    }

    /// <summary>
    /// True when this backend can read back rasterized pixels directly from the active render surface
    /// (independent of window occlusion, off-screen clipping, or desktop composition).
    /// </summary>
    bool SupportsSurfaceCapture => false;

    /// <summary>Arms a one-shot direct render-surface readback on the next presented frame.</summary>
    void RequestNextFrameCapture() { }

    /// <summary>Retrieves and clears the most recent frame captured after <see cref="RequestNextFrameCapture"/>.</summary>
    bool TryConsumeCapturedFrame(out FrameCaptureResult result)
    {
        result = FrameCaptureResult.Failure("Direct render-surface capture is not supported by this backend.");
        return false;
    }

    /// <summary>
    /// Synchronously reads back the most recently presented frame directly from this backend's render surface
    /// without reading from the OS desktop framebuffer.
    /// </summary>
    bool TryCapturePresentedFrame(out FrameCaptureResult result)
    {
        result = FrameCaptureResult.Failure("Direct render-surface capture is not supported by this backend.");
        return false;
    }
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
